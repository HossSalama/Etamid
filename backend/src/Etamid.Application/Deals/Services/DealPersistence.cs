using Etamid.Application.Common;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals;
using Etamid.Domain.Deals;
using Etamid.Domain.Disputes;
using Etamid.Domain.Identity;
using Etamid.Domain.Identity.ValueObjects;
using Etamid.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Deals.Services;

internal static class DealPersistence
{
    /// <summary>Saves; a lost optimistic-concurrency race (double click, parallel request) becomes a 409 instead of a crash.</summary>
    public static async Task<Result> SaveGuardedAsync(this IApplicationDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return Result.Success();
        }
        catch (DbUpdateConcurrencyException)
        {
            return DealErrors.InvalidState;
        }
    }
}

internal static class DealMapper
{
    public static async Task<DealDetailDto> DetailAsync(
        IApplicationDbContext db, Deal d, long viewerId, DateTime now, CancellationToken ct, IFileUrlResolver files)
    {
        var otherId = viewerId == d.BuyerId ? d.SellerId : d.BuyerId;
        var other = await db.Users.AsNoTracking().Where(u => u.Id == otherId)
            .Select(u => new { u.Name, u.Code, u.AvatarFileId, u.PhoneNormalized }).FirstOrDefaultAsync(ct);

        var history = await db.DealStatusHistory.AsNoTracking()
            .Where(h => h.DealId == d.Id)
            .OrderBy(h => h.CreatedAt).ThenBy(h => h.Id)
            .ToListAsync(ct);

        var timeline = history
            .Select(h => new DealTimelineItemDto(h.FromStatus is null ? null : ApiNames.Snake(h.FromStatus), ApiNames.Snake(h.ToStatus), ApiNames.Of(h.ActorType), h.CreatedAt, h.Note))
            .ToList();

        // A pending edit only matters while the deal can still be edited.
        var pendingEdit = d.Status == DealStatus.PendingAcceptance
            ? await db.DealEditRequests.AsNoTracking()
                .Where(e => e.DealId == d.Id && e.Status == EditStatus.Pending)
                .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id)
                .FirstOrDefaultAsync(ct)
            : null;

        string? imageUrl = null;
        if (d.ImageFileId is { } imageFileId)
            imageUrl = files.Resolve(await db.Files.AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == imageFileId, ct));

        // The counterparty's avatar: same resolver as the deal image, null when they never uploaded one.
        string? counterpartyAvatarUrl = null;
        if (other?.AvatarFileId is { } avatarFileId)
            counterpartyAvatarUrl = files.Resolve(await db.Files.AsNoTracking()
                .FirstOrDefaultAsync(f => f.Id == avatarFileId, ct));

        var alreadyRated = d.Status == DealStatus.Released
            && await db.Ratings.AsNoTracking().AnyAsync(x => x.DealId == d.Id, ct);

        // Whether a dispute is OPEN right now: the rate button stays hidden while
        // one is open (a resolved dispute does not hide it). An open dispute
        // always sets IsDisputed, so this query only runs for disputed deals.
        var hasOpenDispute = d.IsDisputed
            && await db.Disputes.AsNoTracking().AnyAsync(
                x => x.DealId == d.Id
                    && (x.Status == DisputeStatus.UnderReview || x.Status == DisputeStatus.AwaitingInfo), ct);

        // Whether any dispute has EVER existed on this deal (one per deal,
        // ever — 13 Dec 2026): hides the dispute action for good and lets
        // clients route contact-support to the existing thread.
        var hasAnyDispute = await db.Disputes.AsNoTracking().AnyAsync(x => x.DealId == d.Id, ct);

        var (companyAr, companyEn, addressText, shippingLatitude, shippingLongitude) =
            await ShippingInfoAsync(db, d, ct);

        // One localized carrier name (Accept-Language), next to the Ar/En pair
        // the app still reads: "أرامكس" / "Aramex" instead of two fields.
        string? shippingCompanyName = companyAr is null
            ? null
            : LanguageHelper.Pick(companyAr, companyEn ?? companyAr);

        // The viewer's wallet balance, for the payment choice on the deal screen:
        // same value Home shows (0 when the wallet is not activated yet).
        var wallet = await db.Wallets.AsNoTracking().FirstOrDefaultAsync(w => w.UserId == viewerId, ct);
        var walletAvailableBalance = wallet is { Activated: true } ? wallet.AvailableBalance : 0m;

        // A rejected deal carries its reason as one localized string (Accept-Language),
        // like the lookup names; null otherwise.
        string? rejectReason = null;
        if (d.RejectReasonId is { } reasonId)
        {
            var reason = await db.Lookups.AsNoTracking()
                .FirstOrDefaultAsync(l => l.Id == reasonId && l.Type == "reject_reason", ct);
            rejectReason = reason is null ? null : LanguageHelper.Pick(reason.NameAr, reason.NameEn);
        }

        // Support WhatsApp from the settings table — same value the
        // ticket-subjects lookup returns.
        var supportWhatsapp = await db.AppSettings.AsNoTracking()
            .Where(s => s.Key == "support_whatsapp")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        // DealAvatar is the deal's product image under the name the Flutter app
        // asks for — deliberately the same value as ImageUrl, not a second image.
        return new DealDetailDto(
            d.Id, d.Number, d.Title, d.Description, d.Amount, d.Currency, ApiNames.Of(d.Status),
            RoleOf(d, viewerId), other?.Name ?? string.Empty, other?.Code ?? string.Empty,
            counterpartyAvatarUrl, other?.PhoneNormalized ?? string.Empty, otherId,
            d.DurationValue, ApiNames.Of(d.DurationUnit), d.NeedShipping, d.ShippingCompanyId, d.ShippingAddressId,
            d.FeeAmount, d.SellerNetAmount, d.IsDisputed, alreadyRated,
            d.CreatedAt, d.RespondDeadlineAt, d.AcceptedAt, d.FundedAt, d.DeliveredAt,
            d.InspectionEndsAt, d.CompletedAt, d.ExpiresAt,
            d.ContractHash, pendingEdit is null ? null : MapEdit(pendingEdit, d),
            DealActions.For(d, viewerId, now, pendingEdit, alreadyRated, hasOpenDispute, hasAnyDispute), timeline, imageUrl, imageUrl,
            companyAr, companyEn, addressText, shippingLatitude, shippingLongitude,
            DealBadge.For(d.Status, d.InspectionDuration, d.InspectionEndsAt, now),
            d.DealDetails, walletAvailableBalance,
            rejectReason, d.RejectNote,
            shippingCompanyName, d.PaymentMethodCode, supportWhatsapp, hasAnyDispute);
    }

    /// <summary>
    /// The frozen snapshot is the source of truth; for deals created before snapshots
    /// existed, fall back to the address as it is now (soft-deleted addresses are
    /// already filtered out of queries, so a deleted address yields no text).
    /// The coordinates follow the same rule: the frozen pair first, the live
    /// address only when the deal never froze one.
    /// </summary>
    public static async Task<(string? CompanyAr, string? CompanyEn, string? AddressText, decimal? Latitude, decimal? Longitude)>
        ShippingInfoAsync(IApplicationDbContext db, Deal d, CancellationToken ct)
    {
        string? companyAr = null, companyEn = null;
        if (d.ShippingCompanyId is { } companyId)
        {
            var company = await db.ShippingCompanies.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == companyId, ct);
            companyAr = company?.NameAr;
            companyEn = company?.NameEn;
        }

        string? addressText = d.ShippingAddressSnapshot;
        decimal? latitude = d.ShippingLatitude, longitude = d.ShippingLongitude;
        if ((addressText is null || latitude is null || longitude is null) && d.ShippingAddressId is { } addressId)
        {
            var address = await db.Addresses.AsNoTracking().FirstOrDefaultAsync(a => a.Id == addressId, ct);
            if (address is not null)
            {
                addressText ??= ShippingSnapshotText(address);
                latitude ??= address.Latitude;
                longitude ??= address.Longitude;
            }
        }

        return (companyAr, companyEn, addressText, latitude, longitude);
    }

    /// <summary>Recipient + phone + full address, capped at the 400-char snapshot column.</summary>
    public static string ShippingSnapshotText(Address a)
    {
        var phone = PhoneNumber.TryParse(a.RecipientPhone, out var p) ? p!.Local : a.RecipientPhone;
        var text = $"{a.RecipientName} — {phone} — {a.FullText}";
        return text.Length <= 400 ? text : text[..400];
    }

    public static DealEditDto MapEdit(DealEditRequest e, Deal d) => new(
        e.Id, e.DealId, e.ProposedById == d.BuyerId ? "buyer" : "seller", ApiNames.Of(e.Status),
        e.PrevAmount, e.PrevDurationValue, e.PrevDurationUnit, e.PrevDescription,
        e.NewAmount, e.NewDurationValue, e.NewDurationUnit, e.NewDescription,
        e.CreatedAt, e.RespondedAt);

    public static string RoleOf(Deal d, long viewerId) => viewerId == d.BuyerId ? "buyer" : "seller";
}
