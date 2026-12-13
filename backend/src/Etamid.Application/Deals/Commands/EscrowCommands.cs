using System.Text.Json;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.CompanyDeals;
using Etamid.Application.Deals;
using Etamid.Application.Deals.Services;
using Etamid.Application.Notifications;
using Etamid.Domain.CompanyDeals;
using Etamid.Domain.Deals;
using Etamid.Domain.Identity;
using Etamid.Domain.Money;
using Etamid.Domain.Notifications;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Deals.Commands;

internal static class IdempotencyRules
{
    public static IRuleBuilderOptions<T, string> MustBeIdempotencyKey<T>(this IRuleBuilder<T, string> rule)
        => rule
            .NotEmpty().WithErrorCode("IDEMPOTENCY_KEY_REQUIRED")
            .MaximumLength(64).WithErrorCode("TOO_LONG");
}

/// <summary>
/// Funding implies acceptance: when the buyer pays for a deal that is still
/// pending acceptance, the payment itself accepts it — with exactly the same
/// checks and side effects as POST /deals/{id}/accept (an open edit proposal
/// blocks it, the 48h respond deadline still applies, the contract is sealed
/// and the seller is notified). A deal that is already awaiting funding skips
/// this step; anything else is still InvalidState. The delivery address
/// flows through here too: a shipping deal needs the buyer-picked address
/// at acceptance, exactly like the accept endpoint.
/// </summary>
internal static class FundingAcceptance
{
    public static async Task<Result> AcceptIfPendingAsync(
        IApplicationDbContext db, Deal deal, long userId, IClock clock,
        NotificationService notifications, CancellationToken ct, long? shippingAddressId = null)
    {
        if (deal.Status == DealStatus.AwaitingFunding) return Result.Success();
        if (deal.Status != DealStatus.PendingAcceptance) return DealErrors.InvalidState;
        if (await db.DealEditRequests.AnyAsync(e => e.DealId == deal.Id && e.Status == EditStatus.Pending, ct))
            return DealErrors.InvalidState;

        var address = await DealShippingAddress.ResolveForAcceptAsync(db, deal, userId, shippingAddressId, ct);
        if (address.IsFailure) return address.Error;

        var settings = await DealSettings.LoadAsync(db, ct);
        var accepted = deal.Accept(userId, settings.PlatformFee, clock.UtcNow, settings.FundingWindow, address.Value.Id, address.Value.Snapshot, address.Value.Latitude, address.Value.Longitude);
        if (accepted.IsFailure) return accepted.Error;

        notifications.Create(deal.SellerId, NotificationType.DealAccepted,
            "NOTIF_DEAL_ACCEPTED_TITLE", "NOTIF_DEAL_ACCEPTED_BODY", deal.Title, dealId: deal.Id);
        return Result.Success();
    }
}

/// <summary>
/// The delivery address at acceptance, resolved once and shared by the
/// accept endpoint and both funding calls. A deal without shipping never
/// needs an address: one sent anyway is ignored. A shipping deal needs the
/// buyer-picked address (it must belong to the buyer and not be deleted),
/// frozen as a snapshot so later edits to the address never rewrite the
/// delivery address the two parties agreed on. The coordinates freeze
/// with the text, so the map pin never moves either.
/// </summary>
internal static class DealShippingAddress
{
    // The (id, frozen snapshot, frozen coordinates) to store at acceptance, or an error.
    public static async Task<Result<(long? Id, string? Snapshot, decimal? Latitude, decimal? Longitude)>> ResolveForAcceptAsync(
        IApplicationDbContext db, Deal deal, long buyerId, long? shippingAddressId, CancellationToken ct)
    {
        if (!deal.NeedShipping) return (null, null, null, null);

        // No id sent: the address the buyer already saved under /me/addresses is used — the default one
        // (the newest saved address is the default automatically). The client never has to copy an id by
        // hand, and the frozen address comes back in the deal detail. With no saved address at all the
        // call is still rejected, exactly as before.
        Address? address;
        if (shippingAddressId is null)
        {
            address = await db.Addresses
                .Where(a => a.UserId == buyerId && a.DeletedAt == null)
                .OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.Id)
                .FirstOrDefaultAsync(ct);
        }
        else
        {
            address = await db.Addresses.FirstOrDefaultAsync(
                a => a.Id == shippingAddressId.Value && a.UserId == buyerId && a.DeletedAt == null, ct);
        }
        if (address is null) return Error.Validation("INVALID_VALUE", "shippingAddressId");
        return (address.Id, DealMapper.ShippingSnapshotText(address), address.Latitude, address.Longitude);
    }
}

// ======================================================================= Fund (start a payment session)
public sealed record FundDealCommand(long DealId, string IdempotencyKey, long? ShippingAddressId = null) : IRequest<Result<FundSessionDto>>;

public sealed class FundDealValidator : AbstractValidator<FundDealCommand>
{
    public FundDealValidator() => RuleFor(x => x.IdempotencyKey).MustBeIdempotencyKey();
}

public sealed class FundDealHandler(
    IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IPaymentGateway gateway, IdempotencyService idempotency, NotificationService notifications)
    : IRequestHandler<FundDealCommand, Result<FundSessionDto>>
{
    private sealed record StoredSession(string RedirectUrl);

    public async Task<Result<FundSessionDto>> Handle(FundDealCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var requestHash = Hashing.Sha256Hex($"fund:{r.DealId}");
        var replay = await idempotency.FindAsync(userId, r.IdempotencyKey, requestHash, ct);
        if (replay.KeyReusedForOtherRequest) return DealErrors.IdempotencyKeyReused;
        if (replay.IsReplay)
        {
            var replayed = JsonSerializer.Deserialize<FundSessionDto>(replay.ResponseBody!)!;
            return replayed with { Provider = string.IsNullOrWhiteSpace(replayed.Provider) ? gateway.Name : replayed.Provider };
        }

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;
        if (userId != deal.BuyerId) return DealErrors.NotAllowed;
        // Paying accepts the deal: a pending deal is accepted here (same rules
        // as the accept endpoint) instead of demanding a separate accept call.
        var accept = await FundingAcceptance.AcceptIfPendingAsync(db, deal, userId, clock, notifications, ct, r.ShippingAddressId);
        if (accept.IsFailure) return accept.Error;
        if (deal.ExpiresAt is { } expiresAt && clock.UtcNow > expiresAt) return DealErrors.FundingExpired;
        if (!deal.IsContractIntact()) return DealErrors.ContractTampered;

        // One open payment per deal: a retry with a new key gets the same checkout, never a second charge.
        var payment = await db.Payments
            .Where(p => p.DealId == deal.Id && (p.Status == PaymentStatus.Initiated || p.Status == PaymentStatus.RequiresAction))
            .OrderByDescending(p => p.Id)
            .FirstOrDefaultAsync(ct);

        string redirectUrl;
        if (payment is not null)
        {
            redirectUrl = JsonSerializer.Deserialize<StoredSession>(payment.ProviderPayload ?? "{}")?.RedirectUrl ?? string.Empty;
        }
        else
        {
            payment = new Payment
            {
                PublicId = Guid.NewGuid(),
                UserId = userId,
                DealId = deal.Id,
                Method = PaymentMethod.BankTransfer,
                Amount = deal.Amount,
                Currency = deal.Currency,
                Status = PaymentStatus.Initiated,
                Provider = gateway.Name,
                IdempotencyKey = Hashing.Sha256Hex($"{userId}:{r.IdempotencyKey}")
            };

            var session = await gateway.CreateSessionAsync(payment.PublicId, payment.Amount, payment.Currency, deal.Id, ct);
            payment.ProviderPaymentId = session.ProviderPaymentId;
            payment.ProviderPayload = JsonSerializer.Serialize(new StoredSession(session.RedirectUrl));
            redirectUrl = session.RedirectUrl;
            db.Payments.Add(payment);
        }

        var dto = new FundSessionDto(
            payment.PublicId, deal.Id, ApiNames.Of(payment.Status), payment.Amount, payment.Currency,
            payment.Provider, payment.ProviderPaymentId ?? string.Empty, redirectUrl);

        idempotency.Stage(userId, r.IdempotencyKey, "POST /deals/{id}/fund", requestHash, 200, JsonSerializer.Serialize(dto));

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;
        return dto;
    }
}

// ======================================================================= Fund from wallet (buyer's own wallet balance)
// The deduction comes from the wallet container — never from a bank
// account. Paying accepts the deal: a pending deal is accepted here (same
// rules as the accept endpoint) instead of demanding a separate accept call.
public sealed record FundDealFromWalletCommand(long DealId, string IdempotencyKey, long? ShippingAddressId = null) : IRequest<Result<DealDetailDto>>;

public sealed class FundDealFromWalletValidator : AbstractValidator<FundDealFromWalletCommand>
{
    public FundDealFromWalletValidator() => RuleFor(x => x.IdempotencyKey).MustBeIdempotencyKey();
}

public sealed class FundDealFromWalletHandler(
    IApplicationDbContext db, ICurrentUser currentUser, IClock clock, EscrowLedgerService ledger, IdempotencyService idempotency, NotificationService notifications, IFileUrlResolver files)
    : IRequestHandler<FundDealFromWalletCommand, Result<DealDetailDto>>
{
    public async Task<Result<DealDetailDto>> Handle(FundDealFromWalletCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var requestHash = Hashing.Sha256Hex($"fund-from-wallet:{r.DealId}");
        var replay = await idempotency.FindAsync(userId, r.IdempotencyKey, requestHash, ct);
        if (replay.KeyReusedForOtherRequest) return DealErrors.IdempotencyKeyReused;
        if (replay.IsReplay)
        {
            var replayed = JsonSerializer.Deserialize<DealDetailDto>(replay.ResponseBody!)!;
            return replayed;
        }

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;
        if (userId != deal.BuyerId) return DealErrors.NotAllowed;
        // Paying accepts the deal: a pending deal is accepted here (same rules
        // as the accept endpoint) instead of demanding a separate accept call.
        // A later failure (wallet, ledger) returns before any save, so the
        // in-memory acceptance is discarded and the deal stays pending.
        var accept = await FundingAcceptance.AcceptIfPendingAsync(db, deal, userId, clock, notifications, ct, r.ShippingAddressId);
        if (accept.IsFailure) return accept.Error;
        if (deal.ExpiresAt is { } expiresAt && clock.UtcNow > expiresAt) return DealErrors.FundingExpired;
        if (!deal.IsContractIntact()) return DealErrors.ContractTampered;

        var wallet = await db.Wallets.FirstOrDefaultAsync(w => w.UserId == userId, ct);
        if (wallet is null || !wallet.Activated) return WalletErrors.NotActivated;

        // Pending + approved withdrawals already earmark money that has not
        // left the wallet yet, so they count against the balance together
        // with this funding.
        var earmarked = await db.WithdrawalRequests.AsNoTracking()
            .Where(w => w.UserId == userId && (w.Status == WithdrawalStatus.Pending || w.Status == WithdrawalStatus.Approved))
            .SumAsync(w => w.Amount, ct);
        if (earmarked + deal.Amount > wallet.AvailableBalance) return WalletErrors.InsufficientBalance;

        // The ledger transaction and the escrow hold reference the payment
        // by its database id, so the payment row is saved first. If the
        // funding save below then loses a concurrency race, the payment
        // stays as a Succeeded row for a funded deal — the money itself
        // is still posted exactly once (SaveGuardedAsync turns the lost
        // race into a 409).
        var payment = new Payment
        {
            PublicId = Guid.NewGuid(),
            UserId = userId,
            DealId = deal.Id,
            Method = PaymentMethod.Wallet,
            Amount = deal.Amount,
            Currency = deal.Currency,
            Status = PaymentStatus.Succeeded,
            Provider = "wallet",
            IdempotencyKey = Hashing.Sha256Hex($"{userId}:{r.IdempotencyKey}")
        };
        db.Payments.Add(payment);
        await db.SaveChangesAsync(ct);

        var funded = deal.MarkFunded(clock.UtcNow);
        if (funded.IsFailure) return funded.Error;

        // The money came from the wallet, whatever the buyer picked at accept.
        deal.SetPaymentMethodCode("wallet");

        var staged = await ledger.StageWalletFundingAsync(deal, payment, wallet, ct);
        if (staged.IsFailure) return staged.Error;

        notifications.Create(deal.SellerId, NotificationType.DealFunded,
            "NOTIF_DEAL_FUNDED_TITLE", "NOTIF_DEAL_FUNDED_BODY", deal.Title, dealId: deal.Id);

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        // Same full detail the accept endpoint returns.
        var dto = await DealMapper.DetailAsync(db, deal, userId, clock.UtcNow, ct, files);

        idempotency.Stage(userId, r.IdempotencyKey, "POST /deals/{id}/fund-from-wallet", requestHash, 200, JsonSerializer.Serialize(dto));
        await db.SaveChangesAsync(ct);
        return dto;
    }
}

// ======================================================================= Payment webhook (trusted, signed)
public sealed record ProcessPaymentWebhookCommand(string RawBody, string? Signature) : IRequest<Result<WebhookResultDto>>;

public sealed class ProcessPaymentWebhookHandler(
    IApplicationDbContext db, IClock clock, IPaymentGateway gateway, IWebhookSignatureVerifier verifier, EscrowLedgerService ledger,
    CompanyEscrowService companyEscrow, NotificationService notifications)
    : IRequestHandler<ProcessPaymentWebhookCommand, Result<WebhookResultDto>>
{
    private const string SucceededType = "payment.succeeded";
    private const string FailedType = "payment.failed";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record WebhookPayload(string? EventId, string? Type, string? ProviderPaymentId, decimal? Amount, string? Currency);

    public async Task<Result<WebhookResultDto>> Handle(ProcessPaymentWebhookCommand r, CancellationToken ct)
    {
        // 1. Nothing is read from the body before the signature is proven.
        if (!verifier.IsValid(r.RawBody, r.Signature)) return DealErrors.WebhookSignatureInvalid;

        WebhookPayload? payload;
        try { payload = JsonSerializer.Deserialize<WebhookPayload>(r.RawBody, Json); }
        catch (JsonException) { payload = null; }

        if (payload is null
            || string.IsNullOrWhiteSpace(payload.EventId) || payload.EventId.Length > 100
            || string.IsNullOrWhiteSpace(payload.Type) || payload.Type.Length > 60
            || string.IsNullOrWhiteSpace(payload.ProviderPaymentId))
            return DealErrors.WebhookPayloadInvalid;

        var provider = gateway.Name.ToLowerInvariant();
        var eventId = payload.EventId;

        // 2. The same event delivered again changes nothing.
        var existing = await db.PaymentWebhookEvents.FirstOrDefaultAsync(e => e.Provider == provider && e.ProviderEventId == eventId, ct);
        if (existing is not null && (existing.Status == WebhookStatus.Processed || existing.Status == WebhookStatus.Ignored))
            return new WebhookResultDto("duplicate");

        // Platform ledger accounts are created before anything else is staged (creating them saves).
        if (payload.Type == SucceededType) await ledger.EnsurePlatformAccountsAsync(ct);

        try
        {
            return await ApplyAsync(payload, r.RawBody, provider, existing, ct);
        }
        catch (DbUpdateException)
        {
            // A parallel delivery of the same event won the unique index: it already did the work.
            var done = await db.PaymentWebhookEvents.AsNoTracking().AnyAsync(
                e => e.Provider == provider && e.ProviderEventId == eventId
                     && (e.Status == WebhookStatus.Processed || e.Status == WebhookStatus.Ignored), ct);
            if (done) return new WebhookResultDto("duplicate");
            throw;
        }
    }

    private async Task<Result<WebhookResultDto>> ApplyAsync(
        WebhookPayload p, string rawBody, string provider, PaymentWebhookEvent? evt, CancellationToken ct)
    {
        var now = clock.UtcNow;

        if (evt is null)
        {
            evt = new PaymentWebhookEvent
            {
                Provider = provider,
                ProviderEventId = p.EventId!,
                EventType = p.Type!,
                Payload = rawBody,
                SignatureValid = true,
                Status = WebhookStatus.Received,
                ReceivedAt = now
            };
            db.PaymentWebhookEvents.Add(evt);
        }
        evt.Attempts++;

        var payment = await db.Payments.FirstOrDefaultAsync(x => x.ProviderPaymentId == p.ProviderPaymentId, ct);
        if (payment is null)
        {
            // Possibly out of order: keep it Failed (not Processed) so the provider's retry is handled later.
            await FinishAsync(evt, WebhookStatus.Failed, "PAYMENT_NOT_FOUND", now, ct);
            return DealErrors.PaymentNotFound;
        }

        switch (p.Type)
        {
            case SucceededType:
                return await OnSucceededAsync(p, evt, payment, now, ct);

            case FailedType:
                // A failure notice that arrives after success never undoes the payment.
                if (payment.Status is PaymentStatus.Initiated or PaymentStatus.RequiresAction)
                {
                    payment.Status = PaymentStatus.Failed;
                    payment.FailureCode = "GATEWAY_DECLINED";
                    await FinishAsync(evt, WebhookStatus.Processed, null, now, ct);
                    return new WebhookResultDto("processed");
                }
                await FinishAsync(evt, WebhookStatus.Ignored, null, now, ct);
                return new WebhookResultDto("ignored");

            default:
                await FinishAsync(evt, WebhookStatus.Ignored, "UNKNOWN_EVENT_TYPE", now, ct);
                return new WebhookResultDto("ignored");
        }
    }

    private async Task<Result<WebhookResultDto>> OnSucceededAsync(
        WebhookPayload p, PaymentWebhookEvent evt, Payment payment, DateTime now, CancellationToken ct)
    {
        // Another event for a payment that is already confirmed: exactly one ledger entry per payment.
        if (payment.Status == PaymentStatus.Succeeded)
        {
            await FinishAsync(evt, WebhookStatus.Ignored, "PAYMENT_ALREADY_SUCCEEDED", now, ct);
            return new WebhookResultDto("ignored");
        }

        var amountOk = p.Amount is not { } paid || paid == payment.Amount;
        var currencyOk = p.Currency is not { } currency || currency.Equals(payment.Currency, StringComparison.OrdinalIgnoreCase);
        if (!amountOk || !currencyOk)
        {
            await FinishAsync(evt, WebhookStatus.Failed, "AMOUNT_MISMATCH", now, ct);
            return new WebhookResultDto("amount_mismatch");
        }

        // Installment payments take the company-deal path; deal payments keep
        // the original path below. The two never mix: a payment carries
        // either DealId or InstallmentId, never both.
        if (payment.InstallmentId is { } installmentId)
            return await OnInstallmentSucceededAsync(p, evt, payment, installmentId, now, ct);

        var deal = payment.DealId is { } dealId ? await db.Deals.FirstOrDefaultAsync(d => d.Id == dealId, ct) : null;
        if (deal is null)
        {
            await FinishAsync(evt, WebhookStatus.Failed, "DEAL_NOT_FOUND", now, ct);
            return new WebhookResultDto("deal_not_found");
        }

        if (deal.Status != DealStatus.AwaitingFunding)
        {
            // The money did arrive but the deal can no longer take it (expired / cancelled): record it, hold nothing,
            // and leave the payment for a refund instead of inventing an escrow.
            payment.Status = PaymentStatus.Succeeded;
            await FinishAsync(evt, WebhookStatus.Ignored, $"DEAL_STATUS_{deal.Status}", now, ct);
            return new WebhookResultDto("deal_not_awaiting_funding");
        }

        var funded = deal.MarkFunded(now);
        if (funded.IsFailure)
        {
            await FinishAsync(evt, WebhookStatus.Failed, funded.Error.Code, now, ct);
            return new WebhookResultDto("failed");
        }

        payment.Status = PaymentStatus.Succeeded;
        var staged = await ledger.StageFundingAsync(deal, payment, ct);
        if (staged.IsFailure)
            return staged.Error;

        notifications.Create(deal.SellerId, NotificationType.DealFunded,
            "NOTIF_DEAL_FUNDED_TITLE", "NOTIF_DEAL_FUNDED_BODY", deal.Title, dealId: deal.Id);

        await FinishAsync(evt, WebhookStatus.Processed, null, now, ct);
        return new WebhookResultDto("processed");
    }

    /// <summary>
    /// Company-installment funding, mirroring the deal path: the payment
    /// lands in escrow, and an already-approved installment releases
    /// immediately; otherwise the approval releases it later. Money that
    /// arrives for a non-active deal or an already-paid installment is
    /// recorded but holds nothing, exactly like the deal path.
    /// </summary>
    private async Task<Result<WebhookResultDto>> OnInstallmentSucceededAsync(
        WebhookPayload p, PaymentWebhookEvent evt, Payment payment, long installmentId, DateTime now, CancellationToken ct)
    {
        var installment = await db.PaymentInstallments.FirstOrDefaultAsync(i => i.Id == installmentId, ct);
        if (installment is null)
        {
            await FinishAsync(evt, WebhookStatus.Failed, "INSTALLMENT_NOT_FOUND", now, ct);
            return CompanyDealErrors.InstallmentNotFound;
        }

        var deal = await db.CompanyDeals.FirstOrDefaultAsync(d => d.Id == installment.CompanyDealId, ct);
        if (deal is null)
        {
            await FinishAsync(evt, WebhookStatus.Failed, "COMPANY_DEAL_NOT_FOUND", now, ct);
            return CompanyDealErrors.NotFound;
        }

        if (deal.Status != CompanyDealStatus.Active)
        {
            payment.Status = PaymentStatus.Succeeded;
            await FinishAsync(evt, WebhookStatus.Ignored, "company_deal_not_active", now, ct);
            return new WebhookResultDto("company_deal_not_active");
        }

        if (installment.Status == InstallmentStatus.Paid)
        {
            payment.Status = PaymentStatus.Succeeded;
            await FinishAsync(evt, WebhookStatus.Ignored, "installment_already_paid", now, ct);
            return new WebhookResultDto("installment_already_paid");
        }

        payment.Status = PaymentStatus.Succeeded;
        installment.PaymentId = payment.Id;
        var staged = await companyEscrow.StageInstallmentFundingAsync(deal, installment, payment, ct);
        if (staged.IsFailure)
            return staged.Error;

        // The counterparty funded the installment: the creator (payee) hears about the funding,
        // and when the installment was already approved the money releases to them in this same save.
        notifications.Create(deal.CreatorUserId, NotificationType.PaymentApproval,
            "NOTIF_INSTALLMENT_FUNDED_TITLE", "NOTIF_INSTALLMENT_FUNDED_BODY",
            installment.Label ?? deal.Title, companyDealId: deal.Id, installmentId: installment.Id);

        if (installment.Status == InstallmentStatus.Approved)
        {
            var released = await companyEscrow.StageInstallmentReleaseAsync(deal, installment, ct);
            if (released.IsFailure)
                return released.Error;

            notifications.Create(deal.CreatorUserId, NotificationType.Wallet,
                "NOTIF_WALLET_RELEASE_TITLE", "NOTIF_WALLET_RELEASE_BODY",
                $"{payment.Amount} {deal.Currency} — {deal.Title}",
                companyDealId: deal.Id, installmentId: installment.Id);
        }

        await FinishAsync(evt, WebhookStatus.Processed, null, now, ct);
        return new WebhookResultDto("processed");
    }

    private async Task FinishAsync(PaymentWebhookEvent evt, WebhookStatus status, string? error, DateTime now, CancellationToken ct)
    {
        evt.Status = status;
        evt.Error = error;
        evt.ProcessedAt = now;
        await db.SaveChangesAsync(ct);
    }
}

// ======================================================================= Release (buyer confirms receipt)
public sealed record ReleaseEscrowCommand(long DealId, string IdempotencyKey) : IRequest<Result<ReleaseResultDto>>;

public sealed class ReleaseEscrowValidator : AbstractValidator<ReleaseEscrowCommand>
{
    public ReleaseEscrowValidator() => RuleFor(x => x.IdempotencyKey).MustBeIdempotencyKey();
}

public sealed class ReleaseEscrowHandler(
    IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IdempotencyService idempotency, EscrowReleaseService release,
    NotificationService notifications)
    : IRequestHandler<ReleaseEscrowCommand, Result<ReleaseResultDto>>
{
    public async Task<Result<ReleaseResultDto>> Handle(ReleaseEscrowCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var requestHash = Hashing.Sha256Hex($"release:{r.DealId}");
        var replay = await idempotency.FindAsync(userId, r.IdempotencyKey, requestHash, ct);
        if (replay.KeyReusedForOtherRequest) return DealErrors.IdempotencyKeyReused;
        if (replay.IsReplay) return JsonSerializer.Deserialize<ReleaseResultDto>(replay.ResponseBody!)!;

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;
        if (userId != deal.BuyerId) return DealErrors.NotAllowed;   // the seller can never confirm receipt for the buyer

        var now = clock.UtcNow;
        var staged = await release.StageReleaseAsync(
            deal, d => d.ConfirmReceipt(userId, now), ReleaseReason.BuyerConfirmed, ct);
        if (staged.IsFailure) return staged.Error;

        notifications.Create(deal.SellerId, NotificationType.Wallet,
            "NOTIF_WALLET_RELEASE_TITLE", "NOTIF_WALLET_RELEASE_BODY",
            $"{deal.Amount} {deal.Currency} — {deal.Title}", dealId: deal.Id);

        var dto = new ReleaseResultDto(
            deal.Id, ApiNames.Of(deal.Status), deal.Amount, deal.FeeAmount ?? 0m, deal.SellerNetAmount ?? deal.Amount);
        idempotency.Stage(userId, r.IdempotencyKey, "POST /deals/{id}/release", requestHash, 200, JsonSerializer.Serialize(dto));

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;
        return dto;
    }
}

// ======================================================================= Scheduled work (system, never exposed over HTTP)
public sealed record DueDealsDto(
    IReadOnlyList<long> ReleaseDealIds, IReadOnlyList<long> ExpireDealIds, IReadOnlyList<long> RefundPendingDealIds);

public sealed record GetDueDealsQuery : IRequest<Result<DueDealsDto>>;

public sealed class GetDueDealsHandler(IApplicationDbContext db, IClock clock) : IRequestHandler<GetDueDealsQuery, Result<DueDealsDto>>
{
    public async Task<Result<DueDealsDto>> Handle(GetDueDealsQuery request, CancellationToken ct)
    {
        var now = clock.UtcNow;

        // Disputed deals are never due: a dispute removes them from automatic release.
        var release = await db.Deals.AsNoTracking()
            .Where(d => d.Status == DealStatus.Inspection && !d.IsDisputed && d.InspectionEndsAt != null && d.InspectionEndsAt <= now)
            .OrderBy(d => d.InspectionEndsAt).Select(d => d.Id).Take(50).ToListAsync(ct);

        var expire = await db.Deals.AsNoTracking()
            .Where(d => (d.Status == DealStatus.PendingAcceptance || d.Status == DealStatus.AwaitingFunding)
                        && d.ExpiresAt != null && d.ExpiresAt < now)
            .OrderBy(d => d.ExpiresAt).Select(d => d.Id).Take(50).ToListAsync(ct);

        // Refunds the admin decided after release that the seller wallet could
        // not cover yet: retried every run until the balance covers them.
        var refundPending = await db.Deals.AsNoTracking()
            .Where(d => d.Status == DealStatus.RefundPending)
            .OrderBy(d => d.Id).Select(d => d.Id).Take(50).ToListAsync(ct);

        return new DueDealsDto(release, expire, refundPending);
    }
}

public sealed record AutoReleaseDealCommand(long DealId) : IRequest<Result>;

public sealed class AutoReleaseDealHandler(IApplicationDbContext db, IClock clock, EscrowReleaseService release, NotificationService notifications)
    : IRequestHandler<AutoReleaseDealCommand, Result>
{
    public async Task<Result> Handle(AutoReleaseDealCommand r, CancellationToken ct)
    {
        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null) return DealErrors.NotFound;

        var now = clock.UtcNow;
        var staged = await release.StageReleaseAsync(deal, d => d.AutoRelease(now), ReleaseReason.AutoRelease, ct);
        if (staged.IsFailure) return staged;

        notifications.Create(deal.SellerId, NotificationType.Wallet,
            "NOTIF_WALLET_RELEASE_TITLE", "NOTIF_WALLET_RELEASE_BODY",
            $"{deal.Amount} {deal.Currency} — {deal.Title}", dealId: deal.Id);

        return await db.SaveGuardedAsync(ct);
    }
}

public sealed record ExpireDealCommand(long DealId) : IRequest<Result>;

public sealed class ExpireDealHandler(IApplicationDbContext db, IClock clock) : IRequestHandler<ExpireDealCommand, Result>
{
    public async Task<Result> Handle(ExpireDealCommand r, CancellationToken ct)
    {
        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null) return DealErrors.NotFound;

        var expired = deal.Expire(clock.UtcNow);
        if (expired.IsFailure) return expired;

        return await db.SaveGuardedAsync(ct);
    }
}
