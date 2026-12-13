using Etamid.Application.AdminAuth;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals.Services;
using Etamid.Application.Notifications;
using Etamid.Domain.Deals;
using Etamid.Domain.Disputes;
using Etamid.Domain.Money;
using Etamid.Domain.Notifications;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Disputes;

// Admin dispute decision + buyer close (Shahd, 13 Dec 2026 — supersedes the
// 16 Nov 2026 "admin never decides" model):
// - Buyer and seller communicate via WhatsApp only; admin-buyer messages in
//   the thread stay as they are.
// - The admin DECIDES: "refunded" (full amount back to the buyer's wallet) or
//   "inspection" (the deal continues as it was; no money moves, release is
//   available again, the original inspection deadline stands untouched).
// - If the parties agree between themselves, the BUYER closes the dispute and
//   the deal continues the same way.
// - The support ticket auto-opened with the dispute auto-closes in all cases.
// Execute-agreement stays available for API callers; the admin UI now offers
// the two decisions instead.

public sealed record DecideDisputeCommand(long DisputeId, string Decision, string? Note = null)
    : IRequest<Result<DisputeDetailDto>>;

public sealed class DecideDisputeValidator : AbstractValidator<DecideDisputeCommand>
{
    public DecideDisputeValidator()
    {
        RuleFor(x => x.Decision).NotEmpty().WithErrorCode("REQUIRED").MaximumLength(40).WithErrorCode("TOO_LONG");
        RuleFor(x => x.Note!).MaximumLength(500).WithErrorCode("TOO_LONG").When(x => x.Note is not null);
    }
}

public sealed class DecideDisputeHandler(
    IApplicationDbContext db, AdminAccessService access, AdminAuditService audit,
    DisputeExecutionService execution, IClock clock, IFileUrlResolver files,
    NotificationService notifications)
    : IRequestHandler<DecideDisputeCommand, Result<DisputeDetailDto>>
{
    public async Task<Result<DisputeDetailDto>> Handle(DecideDisputeCommand r, CancellationToken ct)
    {
        var guard = await access.RequireOperatorAsync(Etamid.Domain.Admin.AdminPermissionCodes.DisputesDecide, ct);
        if (guard.IsFailure) return guard.Error;
        var admin = guard.Value;

        var decision = r.Decision.Trim().ToLowerInvariant();
        if (decision is not ("refunded" or "inspection"))
            return Error.Validation("INVALID_VALUE", "decision");

        var dispute = await db.Disputes.FirstOrDefaultAsync(d => d.Id == r.DisputeId, ct);
        if (dispute is null) return DisputeErrors.NotFound;
        // Only an open dispute can be decided: a second decision (double-click,
        // retry) is a clean conflict and never moves money twice.
        if (!DisputeMapper.IsOpen(dispute.Status)) return DisputeErrors.AlreadyResolved;

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == dispute.DealId, ct);
        if (deal is null) return DealErrors.NotFound;

        var now = clock.UtcNow;
        var statusBefore = dispute.Status.ToString();
        var note = string.IsNullOrWhiteSpace(r.Note) ? null : r.Note.Trim();
        decimal buyerAmount = 0m;

        if (decision == "refunded")
        {
            // Full refund through the existing execution path (escrow hold, or
            // wallet-to-wallet clawback when the deal was already Released).
            var executed = await execution.ExecuteAsync(
                deal, dispute, DisputeResolution.RefundBuyer, null, CreatedByType.Admin, ct,
                DisputeStatus.ResolvedBuyer);
            if (executed.IsSuccess)
            {
                buyerAmount = executed.Value.BuyerAmount;
            }
            else if (executed.Error.Code == WalletErrors.InsufficientBalance.Code)
            {
                // Released deal, seller wallet cannot cover the clawback yet:
                // the decision stands, the deal waits in RefundPending and the
                // maintenance worker completes the refund once covered.
                var pending = deal.MarkRefundPendingAfterDispute(now);
                if (pending.IsFailure) return pending.Error;
                dispute.Status = DisputeStatus.ResolvedBuyer;
                dispute.Resolution = DisputeResolution.RefundBuyer;
                dispute.ResolvedAt = now;
                await execution.CloseDisputeTicketsAsync(deal, dispute, now, ct);
            }
            else return executed.Error;
        }
        else
        {
            // Back to inspection: the deal continues as it was. No money moves,
            // the inspection deadline is NOT shifted.
            var continued = deal.EndDisputeContinue();
            if (continued.IsFailure) return continued.Error;
            await execution.UnfreezeHoldAsync(deal, ct);
            dispute.Status = DisputeStatus.ResolvedSeller;
            dispute.Resolution = DisputeResolution.None;
            dispute.ResolvedAt = now;
            await execution.CloseDisputeTicketsAsync(deal, dispute, now, ct);
        }

        dispute.ResolutionNote = note;
        dispute.ResolvedByAdminId = admin.Id;

        db.DisputeMessages.Add(new DisputeMessage
        {
            DisputeId = dispute.Id,
            SenderType = DisputeSenderType.Admin,
            SenderAdminId = admin.Id,
            Message = decision == "refunded"
                ? "Admin decision: refunded — the full amount returns to the buyer's wallet."
                    + (note is null ? string.Empty : $" {note}")
                : "Admin decision: the deal continues (back to inspection)."
                    + (note is null ? string.Empty : $" {note}"),
            IsInternalNote = false
        });

        // Both parties hear about the decision; the buyer also hears about the
        // wallet movement when the refund already landed.
        notifications.NotifyDisputeDecision(deal, dispute.Id, sellerAmount: 0m, buyerAmount);

        audit.Record(Etamid.Domain.Admin.AuditActorType.Admin, admin.Id, "admin.dispute.decide", "Dispute", dispute.Id,
            new { status = statusBefore, resolution = "None" },
            new
            {
                status = dispute.Status.ToString(),
                decision,
                dealStatus = deal.Status.ToString(),
                buyerAmount,
                note
            });

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        deal = await db.Deals.AsNoTracking().FirstAsync(d => d.Id == dispute.DealId, ct);
        // viewerId 0 = nobody: an admin id must never be compared with the buyer/seller user ids.
        return await DisputeMapper.DetailAsync(
            db, dispute, deal.BuyerId, deal.SellerId, deal.Title, deal.Amount, deal.Currency,
            0L, true, ct, files);
    }
}

// ---------- POST /deals/{id}/dispute/close ----------
// The parties agreed between themselves (WhatsApp): the buyer closes the
// dispute and the deal continues as it was — release available again, and a
// new dispute may be opened while still inside the window.

public sealed record CloseDisputeCommand(long DealId) : IRequest<Result<DisputeDetailDto>>;

public sealed class CloseDisputeHandler(
    IApplicationDbContext db, ICurrentUser currentUser, DisputeExecutionService execution,
    IClock clock, IFileUrlResolver files, NotificationService notifications)
    : IRequestHandler<CloseDisputeCommand, Result<DisputeDetailDto>>
{
    public async Task<Result<DisputeDetailDto>> Handle(CloseDisputeCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;
        // Only the buyer closes the dispute (the seller never opened it).
        if (userId != deal.BuyerId) return DealErrors.NotAllowed;

        var dispute = await db.Disputes
            .Where(d => d.DealId == deal.Id).OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct);
        if (dispute is null) return DisputeErrors.NotFound;
        if (!DisputeMapper.IsOpen(dispute.Status)) return DisputeErrors.AlreadyResolved;

        var now = clock.UtcNow;
        var continued = deal.EndDisputeContinue();
        if (continued.IsFailure) return continued.Error;
        await execution.UnfreezeHoldAsync(deal, ct);

        dispute.Status = DisputeStatus.Closed;
        dispute.Resolution = DisputeResolution.None;
        dispute.ResolvedAt = now;
        await execution.CloseDisputeTicketsAsync(deal, dispute, now, ct);

        notifications.Create(deal.SellerId, NotificationType.DisputeUpdate,
            "NOTIF_DISPUTE_UPDATE_TITLE", "NOTIF_DISPUTE_UPDATE_BODY", deal.Title,
            dealId: deal.Id, disputeId: dispute.Id);

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        return await DisputeMapper.DetailAsync(
            db, dispute, deal.BuyerId, deal.SellerId, deal.Title, deal.Amount, deal.Currency,
            userId, false, ct, files);
    }
}

// ---------- Scheduled: complete a RefundPending refund once covered ----------
// Sent by EscrowMaintenanceWorker for every RefundPending deal. Only deals the
// admin decided "refunded" after release land here (seller wallet could not
// cover the clawback at decision time); anything else is a clean skip.

public sealed record CompletePendingRefundCommand(long DealId) : IRequest<Result>;

public sealed class CompletePendingRefundHandler(
    IApplicationDbContext db, EscrowLedgerService ledger, NotificationService notifications)
    : IRequestHandler<CompletePendingRefundCommand, Result>
{
    public async Task<Result> Handle(CompletePendingRefundCommand r, CancellationToken ct)
    {
        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null) return DealErrors.NotFound;
        if (deal.Status != DealStatus.RefundPending) return DealErrors.InvalidState;

        var dispute = await db.Disputes
            .Where(d => d.DealId == deal.Id && d.Status == DisputeStatus.ResolvedBuyer
                        && d.Resolution == DisputeResolution.RefundBuyer)
            .OrderByDescending(d => d.Id).FirstOrDefaultAsync(ct);
        if (dispute is null) return DisputeErrors.InvalidState;

        var hold = await db.EscrowHolds.FirstOrDefaultAsync(h => h.DealId == deal.Id, ct);
        if (hold is null || hold.Status != EscrowStatus.Released) return DealErrors.EscrowNotHeld;

        var sellerWallet = await ledger.GetOrCreateWalletAsync(deal.SellerId, ct);
        var buyerWallet = await ledger.GetOrCreateWalletAsync(deal.BuyerId, ct);
        await ledger.EnsurePlatformAccountsAsync(ct);

        // Same wallet-to-wallet clawback as the decision-time path; its
        // idempotency key makes a replay fail instead of paying twice, and an
        // uncovered balance returns InsufficientBalance (the worker retries
        // next run, nothing staged).
        var staged = await ledger.StagePostReleaseDisputeExecutionAsync(
            deal, hold, DisputeResolution.RefundBuyer, sellerShare: 0m,
            sellerWallet, buyerWallet, CreatedByType.System, ct);
        if (staged.IsFailure) return staged.Error;

        var completed = deal.CompletePendingRefund();
        if (completed.IsFailure) return completed.Error;

        notifications.Create(deal.BuyerId, NotificationType.Wallet,
            "NOTIF_WALLET_REFUND_TITLE", "NOTIF_WALLET_REFUND_BODY",
            $"{staged.Value.BuyerAmount} {deal.Currency} — {deal.Title}",
            dealId: deal.Id, disputeId: dispute.Id);
        notifications.Create(deal.SellerId, NotificationType.DisputeUpdate,
            "NOTIF_DISPUTE_UPDATE_TITLE", "NOTIF_DISPUTE_UPDATE_BODY", deal.Title,
            dealId: deal.Id, disputeId: dispute.Id);

        return await db.SaveGuardedAsync(ct);
    }
}
