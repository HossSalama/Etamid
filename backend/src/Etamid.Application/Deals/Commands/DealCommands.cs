using Etamid.Application.Common;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals.Services;
using Etamid.Application.Disputes;
using Etamid.Application.Identity.Validation;
using Etamid.Application.Notifications;
using Etamid.Application.Support;
using Etamid.Domain.Deals;
using Etamid.Domain.Disputes;
using Etamid.Domain.Files;
using Etamid.Domain.Money;
using Etamid.Domain.Notifications;
using Etamid.Domain.Support;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Deals.Commands;

// ======================================================================= Create
// Only the seller creates a deal: the seller names the buyer, picks shipping
// (and the carrier) when needed, and the buyer supplies the delivery address
// when accepting. No tracking number in v1 — delivery ends with the buyer's
// receipt confirmation.
public sealed record CreateDealCommand(
    string Title, string BuyerPhoneOrCode, string Description, decimal Amount,
    int DurationValue, string DurationUnit, bool NeedShipping,
    long? ShippingCompanyId,
    string? ImagePublicId = null, string? DealDetails = null) : IRequest<Result<DealDetailDto>>;

public sealed class CreateDealValidator : AbstractValidator<CreateDealCommand>
{
    public CreateDealValidator()
    {
        RuleFor(x => x.Title).MustBeRequired(150);
        RuleFor(x => x.BuyerPhoneOrCode).MustBeRequired(50);
        RuleFor(x => x.Description).MustBeRequired(200);
        RuleFor(x => x.DealDetails!).MaximumLength(2000).WithErrorCode("TOO_LONG").When(x => x.DealDetails is not null);
        // Minimum is the platform fee (platform_fee_amount, default 50 SAR): the
        // seller's net is Amount - fee, and Deal.Accept already rejects Amount <= fee
        // with DEAL_AMOUNT_TOO_LOW, so a deal at or below the fee could never be accepted.
        RuleFor(x => x.Amount)
            .GreaterThan(50m).WithErrorCode("DEAL_AMOUNT_INVALID")
            .LessThanOrEqualTo(10_000_000m).WithErrorCode("DEAL_AMOUNT_INVALID")
            .Must(a => decimal.Round(a, 2) == a).WithErrorCode("DEAL_AMOUNT_INVALID");
        RuleFor(x => x.DurationValue).InclusiveBetween(1, 365).WithErrorCode("INVALID_VALUE");
        RuleFor(x => x.DurationUnit)
            .NotEmpty().WithErrorCode("REQUIRED")
            .Must(u => u.Equals("hour", StringComparison.OrdinalIgnoreCase) || u.Equals("day", StringComparison.OrdinalIgnoreCase))
            .WithErrorCode("INVALID_VALUE");
        RuleFor(x => x.ShippingCompanyId).NotNull().WithErrorCode("REQUIRED").When(x => x.NeedShipping);
        RuleFor(x => x.ImagePublicId)
            .Must(id => string.IsNullOrWhiteSpace(id) || Guid.TryParse(id.Trim(), out _))
            .WithErrorCode("INVALID_VALUE");
    }
}

public sealed class CreateDealHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IFileUrlResolver files, NotificationService notifications)
    : IRequestHandler<CreateDealCommand, Result<DealDetailDto>>
{
    public async Task<Result<DealDetailDto>> Handle(CreateDealCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } sellerId) return CommonErrors.Unauthorized;

        var buyer = await UserLookup.FindByPhoneOrCodeAsync(db, r.BuyerPhoneOrCode, ct);
        if (buyer is null) return DealErrors.BuyerNotFound;
        if (buyer.Id == sellerId) return DealErrors.SameParties;

        // An image is optional, but when supplied it must be an image the seller
        // uploaded for this purpose — never another user's file, a non-image,
        // or a deleted/quarantined one. The same generic error covers all cases
        // so file ids cannot be probed.
        long? imageFileId = null;
        if (!string.IsNullOrWhiteSpace(r.ImagePublicId) && Guid.TryParse(r.ImagePublicId.Trim(), out var publicId))
        {
            var image = await db.Files.FirstOrDefaultAsync(f => f.PublicId == publicId, ct);
            if (image is null || image.OwnerUserId != sellerId || image.Purpose != FilePurpose.DealImage
                || image.Status != FileStatus.Uploaded || !image.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return Error.Validation("INVALID_VALUE", "imagePublicId");
            image.Status = FileStatus.Attached;
            imageFileId = image.Id;
        }

        // The seller picks the carrier when shipping; the delivery address comes
        // from the buyer at acceptance and is frozen into the deal then.
        if (r.NeedShipping)
        {
            var companyId = r.ShippingCompanyId!.Value;
            if (!await db.ShippingCompanies.AnyAsync(c => c.Id == companyId && c.IsActive, ct))
                return Error.Validation("INVALID_VALUE", "shippingCompanyId");
        }

        var settings = await DealSettings.LoadAsync(db, ct);
        var unit = r.DurationUnit.Trim().Equals("hour", StringComparison.OrdinalIgnoreCase) ? DurationUnit.Hour : DurationUnit.Day;
        var now = clock.UtcNow;

        var created = Deal.Create(
            buyer.Id, sellerId, r.Title, r.Description, r.Amount, r.DurationValue, unit,
            r.NeedShipping, r.ShippingCompanyId, null, imageFileId,
            settings.Currency, now, settings.RespondWindow, dealDetails: r.DealDetails);
        if (created.IsFailure) return created.Error;

        db.Deals.Add(created.Value);
        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        // After the save, so the notification carries the real deal id
        // (before it, Id is still 0 and the push deep-link pointed nowhere).
        notifications.Create(created.Value.BuyerId, NotificationType.DealRequest,
            "NOTIF_DEAL_REQUEST_TITLE", "NOTIF_DEAL_REQUEST_BODY", created.Value.Title, dealId: created.Value.Id);
        await db.SaveChangesAsync(ct);

        return await DealMapper.DetailAsync(db, created.Value, sellerId, now, ct, files);
    }
}

// ======================================================================= Accept
// Accept takes an optional body: the payment method the buyer picked
// (apple_pay / mada / wallet / card), recorded on the deal so the detail
// screen can show it, plus the delivery address the buyer picked on the
// accept page. The address is required when the deal needs shipping and is
// frozen into the deal before the contract is sealed. An old client that
// sends no body is fine for a deal without shipping — the method stays
// unknown until funding (funding from the wallet records "wallet").
public sealed record AcceptDealCommand(long DealId, string? PaymentMethod = null, long? ShippingAddressId = null) : IRequest<Result<DealDetailDto>>;

public sealed class AcceptDealValidator : AbstractValidator<AcceptDealCommand>
{
    private static readonly string[] Methods = ["apple_pay", "mada", "card", "wallet"];

    public AcceptDealValidator()
    {
        RuleFor(x => x.PaymentMethod)
            .Must(m => m is not null && Methods.Contains(m.Trim().ToLowerInvariant()))
            .WithErrorCode("INVALID_VALUE")
            .When(x => x.PaymentMethod is not null);
    }
}

public sealed class AcceptDealHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IFileUrlResolver files, NotificationService notifications)
    : IRequestHandler<AcceptDealCommand, Result<DealDetailDto>>
{
    public async Task<Result<DealDetailDto>> Handle(AcceptDealCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;

        // Accepting the original terms must not silently bypass an open edit proposal.
        if (await db.DealEditRequests.AnyAsync(e => e.DealId == deal.Id && e.Status == EditStatus.Pending, ct))
            return DealErrors.InvalidState;

        // A double accept stays InvalidState even when the address is missing:
        // the state guard runs before the address rule.
        if (deal.Status != DealStatus.PendingAcceptance) return DealErrors.InvalidState;

        var address = await DealShippingAddress.ResolveForAcceptAsync(db, deal, userId, r.ShippingAddressId, ct);
        if (address.IsFailure) return address.Error;

        var settings = await DealSettings.LoadAsync(db, ct);
        var now = clock.UtcNow;

        // Accept freezes price, duration and terms into the digital contract (snapshot + hash).
        var accepted = deal.Accept(userId, settings.PlatformFee, now, settings.FundingWindow, address.Value.Id, address.Value.Snapshot, address.Value.Latitude, address.Value.Longitude);
        if (accepted.IsFailure) return accepted.Error;

        if (r.PaymentMethod is not null) deal.SetPaymentMethodCode(r.PaymentMethod.Trim().ToLowerInvariant());

        notifications.Create(deal.SellerId, NotificationType.DealAccepted,
            "NOTIF_DEAL_ACCEPTED_TITLE", "NOTIF_DEAL_ACCEPTED_BODY", deal.Title, dealId: deal.Id);

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        return await DealMapper.DetailAsync(db, deal, userId, now, ct, files);
    }
}

// ======================================================================= Reject
public sealed record RejectDealCommand(long DealId, long ReasonId, string? Note) : IRequest<Result<DealDetailDto>>;

public sealed class RejectDealValidator : AbstractValidator<RejectDealCommand>
{
    public RejectDealValidator()
    {
        RuleFor(x => x.ReasonId).GreaterThan(0).WithErrorCode("REQUIRED");
        RuleFor(x => x.Note!).MaximumLength(200).WithErrorCode("TOO_LONG").When(x => x.Note is not null);
    }
}

public sealed class RejectDealHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IFileUrlResolver files, NotificationService notifications)
    : IRequestHandler<RejectDealCommand, Result<DealDetailDto>>
{
    public async Task<Result<DealDetailDto>> Handle(RejectDealCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;

        if (!await db.Lookups.AnyAsync(l => l.Id == r.ReasonId && l.Type == "reject_reason" && l.IsActive, ct))
            return Error.Validation("INVALID_VALUE", "reasonId");

        var now = clock.UtcNow;
        var rejected = deal.Reject(userId, r.ReasonId, r.Note, now);
        if (rejected.IsFailure) return rejected.Error;

        // A rejected deal has no open proposals left.
        var pending = await db.DealEditRequests
            .Where(e => e.DealId == deal.Id && e.Status == EditStatus.Pending)
            .ToListAsync(ct);
        foreach (var edit in pending)
        {
            edit.Status = EditStatus.Cancelled;
            edit.RespondedAt = now;
            edit.RespondedById = userId;
        }

        notifications.Create(deal.SellerId, NotificationType.DealRejected,
            "NOTIF_DEAL_REJECTED_TITLE", "NOTIF_DEAL_REJECTED_BODY", deal.Title, dealId: deal.Id);

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        return await DealMapper.DetailAsync(db, deal, userId, now, ct, files);
    }
}

// ======================================================================= Dispute
// Only the buyer opens a dispute (design decision, 16 Nov 2026): the seller
// never opens one, and the two parties never message each other — each side
// talks to the admin only. The buyer may attach up to 5 files when opening.
public sealed record OpenDisputeCommand(
    long DealId, long ReasonId, string Details, IReadOnlyList<string>? FilePublicIds = null)
    : IRequest<Result<DisputeDto>>;

public sealed class OpenDisputeValidator : AbstractValidator<OpenDisputeCommand>
{
    public OpenDisputeValidator()
    {
        RuleFor(x => x.ReasonId).GreaterThan(0).WithErrorCode("REQUIRED");
        RuleFor(x => x.Details).MustBeRequired(200);
        RuleFor(x => x.FilePublicIds)
            .Must(ids => ids is null || ids.Count <= 5).WithErrorCode("INVALID_VALUE");
    }
}

public sealed class OpenDisputeHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, NotificationService notifications, IFileUrlResolver fileUrls)
    : IRequestHandler<OpenDisputeCommand, Result<DisputeDto>>
{
    public async Task<Result<DisputeDto>> Handle(OpenDisputeCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var deal = await db.Deals.FirstOrDefaultAsync(d => d.Id == r.DealId, ct);
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;

        // Only the buyer opens a dispute (design decision, 16 Nov 2026).
        if (userId != deal.BuyerId) return DealErrors.NotAllowed;

        // Exactly one dispute per deal, ever (13 Dec 2026): once a dispute has
        // existed — decided by the admin or closed by the buyer — no second one
        // may be opened, even inside the window. While the first is still open
        // the error stays DEAL_DISPUTED, as before.
        var existingDisputeStatus = await db.Disputes.AsNoTracking()
            .Where(d => d.DealId == deal.Id)
            .Select(d => (DisputeStatus?)d.Status)
            .FirstOrDefaultAsync(ct);
        if (existingDisputeStatus is { } existing)
            return existing is DisputeStatus.UnderReview or DisputeStatus.AwaitingInfo
                ? DealErrors.Disputed
                : DealErrors.DisputeAlreadyExists;

        var reason = await db.Lookups.FirstOrDefaultAsync(
            l => l.Id == r.ReasonId && l.Type == "dispute_reason" && l.IsActive, ct);
        if (reason is null) return Error.Validation("INVALID_VALUE", "reasonId");

        // Attachments uploaded for this dispute (purpose "dispute", still unattached):
        // every id must parse, exist, and belong to the buyer, otherwise nothing opens.
        var publicIds = new List<Guid>();
        foreach (var raw in r.FilePublicIds ?? [])
        {
            if (string.IsNullOrWhiteSpace(raw) || !Guid.TryParse(raw.Trim(), out var parsed))
                return Error.Validation("INVALID_VALUE", "filePublicIds");
            if (!publicIds.Contains(parsed)) publicIds.Add(parsed);
        }

        var files = new List<StoredFile>();
        if (publicIds.Count > 0)
        {
            files = await db.Files.Where(f => publicIds.Contains(f.PublicId)).ToListAsync(ct);
            if (files.Count != publicIds.Count
                || files.Any(f => f.OwnerUserId != userId || f.Purpose != FilePurpose.Dispute
                    || f.Status != FileStatus.Uploaded))
                return Error.Validation("INVALID_VALUE", "filePublicIds");
        }

        var hold = await db.EscrowHolds.FirstOrDefaultAsync(h => h.DealId == deal.Id, ct);
        var now = clock.UtcNow;

        // From here on nothing releases this money automatically: the deal is flagged
        // IsDisputed (its status stays Inspection / Released) and the hold is frozen.
        var opened = deal.OpenDispute(userId, now);
        if (opened.IsFailure) return opened.Error;
        if (hold is null) return DealErrors.EscrowNotHeld;
        // A dispute during inspection freezes the held escrow; a dispute opened after
        // completion finds the hold already released (the money is with the seller),
        // so there is nothing to freeze — the dispute is a claim on the seller's wallet.
        if (hold.Status == EscrowStatus.Held) hold.Status = EscrowStatus.FrozenDispute;
        else if (hold.Status != EscrowStatus.Released) return DealErrors.EscrowNotHeld;

        var dispute = new Dispute
        {
            Number = $"DSP-{deal.Id:D6}",
            DealId = deal.Id,
            OpenedById = userId,
            AgainstUserId = deal.SellerId,
            ReasonId = r.ReasonId,
            Details = r.Details.Trim(),
            Status = DisputeStatus.UnderReview,
            Resolution = DisputeResolution.None
        };
        db.Disputes.Add(dispute);

        // Files attached at opening (standalone attachments, no message).
        // Attached through the dispute's navigation, so EF sets DisputeId from the
        // tracked dispute — never a temporary key value (setting DisputeId to the
        // temporary id broke the save on real SQL Server: open-with-file returned
        // INTERNAL_ERROR while open-without-file worked).
        foreach (var file in files)
        {
            file.Status = FileStatus.Attached;
            dispute.Attachments.Add(new DisputeAttachment
            {
                MessageId = null,
                FileId = file.Id,
                UploadedByUserId = userId
            });
        }


        // The dispute also opens a support ticket linked to the deal, so the user
        // finds it under his requests and the admin in the support list (Dec 2026).
        // The dispute itself stays: it owns the money execution, the reason, the
        // messages and the resolution — the ticket is only the window into it.
        // The dispute number is part of the subject: it marks the ticket as
        // dispute-originated (the ticket has no dispute flag) and is how the
        // ticket is found again to close it when the dispute closes.
        var ticket = new SupportTicket
        {
            Number = "TMP-" + Guid.NewGuid().ToString("N")[..8],
            UserId = userId,
            DealId = deal.Id,
            SubjectId = null,
            Subject = $"{LanguageHelper.Pick("نزاع", "Dispute")} {dispute.Number}: " +
                      LanguageHelper.Pick(reason.NameAr, reason.NameEn),
            Message = r.Details.Trim(),
            Status = TicketStatus.Open
        };
        db.SupportTickets.Add(ticket);

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        // Number is unique and the id is only known after the insert: SUP-{id}
        // once the row exists (same pattern as SupportTicketCreation.InsertAsync).
        ticket.Number = $"SUP-{ticket.Id:D6}";
        db.SupportTicketMessages.Add(new SupportTicketMessage
        {
            TicketId = ticket.Id,
            SenderType = TicketSenderType.User,
            SenderUserId = userId,
            Message = r.Details.Trim()
        });
        saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;

        // After the save, so the notification carries the real dispute id
        // (before it, Id is still 0 and the push deep-link pointed nowhere).
        notifications.Create(dispute.AgainstUserId, NotificationType.DisputeUpdate,
            "NOTIF_DISPUTE_UPDATE_TITLE", "NOTIF_DISPUTE_UPDATE_BODY", deal.Title,
            dealId: deal.Id, disputeId: dispute.Id);
        await db.SaveChangesAsync(ct);

        // The open response carries the same created-at and reason names the
        // detail endpoint already returns: the reason names come from the
        // dispute_reason lookup row, already loaded above for validation
        // (no second query needed — the row was fetched to validate reasonId).
        var disputeFiles = files.Select(f => new DisputeFileDto(
            TicketMapper.FileType(f), fileUrls.Resolve(f),
            f.FileName, f.ContentType, f.SizeBytes, f.CreatedAt)).ToList();
        return new DisputeDto(dispute.Id, dispute.Number, deal.Id, ApiNames.Of(dispute.Status), DisputeMapper.StatusText(dispute.Status), dispute.CreatedAt, reason.NameAr, reason.NameEn, disputeFiles);
    }
}
