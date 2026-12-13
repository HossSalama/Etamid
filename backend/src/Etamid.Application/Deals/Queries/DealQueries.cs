using Etamid.Application.Common;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Common.Models;
using Etamid.Application.Deals.Services;
using Etamid.Domain.Deals;
using Etamid.Domain.Disputes;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Deals.Queries;

public sealed record GetMyDealsQuery(string? Role, string? Tab, int Page = 1, int PageSize = 20)
    : IRequest<Result<PagedResult<DealSummaryDto>>>;

public sealed class GetMyDealsHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IFileUrlResolver files)
    : IRequestHandler<GetMyDealsQuery, Result<PagedResult<DealSummaryDto>>>
{
    public async Task<Result<PagedResult<DealSummaryDto>>> Handle(GetMyDealsQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var role = r.Role?.Trim().ToLowerInvariant();
        if (role is not (null or "" or "buyer" or "seller")) return Error.Validation("INVALID_VALUE", "role");

        var tab = r.Tab?.Trim().ToLowerInvariant();
        if (tab is not (null or "" or DealCategory.New or DealCategory.InProgress or DealCategory.Completed))
            return Error.Validation("INVALID_VALUE", "tab");

        var page = Math.Max(r.Page, 1);
        var pageSize = Math.Clamp(r.PageSize, 1, 50);

        var query = db.Deals.AsNoTracking().Where(d => d.BuyerId == userId || d.SellerId == userId);
        if (role == "buyer") query = query.Where(d => d.BuyerId == userId);
        if (role == "seller") query = query.Where(d => d.SellerId == userId);
        if (!string.IsNullOrEmpty(tab))
        {
            var statuses = DealActions.StatusesOf(tab);
            query = query.Where(d => statuses.Contains(d.Status));
        }

        var total = await query.CountAsync(ct);
        var deals = await query
            .OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var otherIds = deals.Select(d => d.BuyerId == userId ? d.SellerId : d.BuyerId).Distinct().ToList();
        var others = await db.Users.AsNoTracking()
            .Where(u => otherIds.Contains(u.Id))
            .Select(u => new { u.Id, u.Name, u.Code, u.AvatarFileId, u.PhoneNormalized })
            .ToDictionaryAsync(u => u.Id, ct);

        var stores = otherIds.Count == 0
            ? new Dictionary<long, Domain.Identity.StoreProfile>()
            : await db.StoreProfiles.AsNoTracking()
                .Where(s => otherIds.Contains(s.UserId))
                .ToDictionaryAsync(s => s.UserId, ct);

        var now = clock.UtcNow;
        var dealIds = deals.Select(d => d.Id).ToList();
        var pendingEdits = await db.DealEditRequests.AsNoTracking()
            .Where(e => dealIds.Contains(e.DealId) && e.Status == EditStatus.Pending)
            .ToDictionaryAsync(e => e.DealId, ct);

        var ratedDealIds = await db.Ratings.AsNoTracking()
            .Where(x => dealIds.Contains(x.DealId))
            .Select(x => x.DealId)
            .ToHashSetAsync(ct);

        // Deals with an open dispute (UnderReview / AwaitingInfo): the rate button
        // stays hidden while one is open, even though the deal still reads Released.
        var openDisputeDealIds = await db.Disputes.AsNoTracking()
            .Where(x => dealIds.Contains(x.DealId)
                && (x.Status == DisputeStatus.UnderReview || x.Status == DisputeStatus.AwaitingInfo))
            .Select(x => x.DealId)
            .ToHashSetAsync(ct);

        // Deals that have ever had a dispute: exactly one per deal, so the
        // dispute action is never offered again once one has existed.
        var anyDisputeDealIds = await db.Disputes.AsNoTracking()
            .Where(x => dealIds.Contains(x.DealId))
            .Select(x => x.DealId)
            .ToHashSetAsync(ct);

        var imageFileIds = deals.Where(d => d.ImageFileId is not null).Select(d => d.ImageFileId!.Value)
            .Concat(others.Values.Where(o => o.AvatarFileId is not null).Select(o => o.AvatarFileId!.Value))
            .Distinct().ToList();
        var imageFiles = imageFileIds.Count == 0
            ? new Dictionary<long, Domain.Files.StoredFile>()
            : await db.Files.AsNoTracking().Where(f => imageFileIds.Contains(f.Id)).ToDictionaryAsync(f => f.Id, ct);

        var companyIds = deals.Where(d => d.ShippingCompanyId is not null).Select(d => d.ShippingCompanyId!.Value).Distinct().ToList();
        var companies = companyIds.Count == 0
            ? new Dictionary<long, Domain.Config.ShippingCompany>()
            : await db.ShippingCompanies.AsNoTracking().Where(c => companyIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, ct);

        var addressIds = deals.Where(d => d.ShippingAddressId is not null).Select(d => d.ShippingAddressId!.Value).Distinct().ToList();
        var addresses = addressIds.Count == 0
            ? new Dictionary<long, Domain.Identity.Address>()
            : await db.Addresses.AsNoTracking().Where(a => addressIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);

        // Support WhatsApp from the settings table — same value the
        // ticket-subjects lookup returns, on every deal card.
        var supportWhatsapp = await db.AppSettings.AsNoTracking()
            .Where(s => s.Key == "support_whatsapp")
            .Select(s => s.Value)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        IReadOnlyList<DealSummaryDto> items = deals.Select(d =>
        {
            var otherId = d.BuyerId == userId ? d.SellerId : d.BuyerId;
            others.TryGetValue(otherId, out var other);
            stores.TryGetValue(otherId, out var store);
            pendingEdits.TryGetValue(d.Id, out var pendingEdit);
            string? imageUrl = null;
            if (d.ImageFileId is { } imageFileId && imageFiles.TryGetValue(imageFileId, out var imageFile))
                imageUrl = files.Resolve(imageFile);
            string? counterpartyAvatarUrl = null;
            if (other?.AvatarFileId is { } avatarFileId && imageFiles.TryGetValue(avatarFileId, out var avatarFile))
                counterpartyAvatarUrl = files.Resolve(avatarFile);
            companies.TryGetValue(d.ShippingCompanyId ?? -1, out var company);
            var addressText = d.ShippingAddressSnapshot;
            decimal? shippingLatitude = d.ShippingLatitude, shippingLongitude = d.ShippingLongitude;
            if (d.ShippingAddressId is { } addressId
                && addresses.TryGetValue(addressId, out var address))
            {
                addressText ??= DealMapper.ShippingSnapshotText(address);
                shippingLatitude ??= address.Latitude;
                shippingLongitude ??= address.Longitude;
            }
            return new DealSummaryDto(
                d.Id, d.Number, d.Title, d.Amount, d.Currency, ApiNames.Of(d.Status),
                DealMapper.RoleOf(d, userId), other?.Name ?? string.Empty, other?.Code ?? string.Empty,
                d.CreatedAt, DealActions.For(d, userId, now, pendingEdit, ratedDealIds.Contains(d.Id), openDisputeDealIds.Contains(d.Id), anyDisputeDealIds.Contains(d.Id)), imageUrl,
                d.NeedShipping, company?.NameAr, company?.NameEn, addressText, shippingLatitude, shippingLongitude,
                otherId,
                DealBadge.For(d.Status, d.InspectionDuration, d.InspectionEndsAt, now),
                store?.StoreName,
                d.Description,
                counterpartyAvatarUrl, other?.PhoneNormalized,
                d.DealDetails, d.DurationValue, ApiNames.Of(d.DurationUnit),
                company is null ? null : LanguageHelper.Pick(company.NameAr, company.NameEn),
                d.PaymentMethodCode, d.CompletedAt, supportWhatsapp, d.IsDisputed);
        }).ToList();

        return new PagedResult<DealSummaryDto>(items, page, pageSize, total);
    }
}

public sealed record GetDealQuery(long DealId) : IRequest<Result<DealDetailDto>>;

public sealed class GetDealHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock, IFileUrlResolver files)
    : IRequestHandler<GetDealQuery, Result<DealDetailDto>>
{
    public async Task<Result<DealDetailDto>> Handle(GetDealQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var deal = await db.Deals.AsNoTracking().FirstOrDefaultAsync(d => d.Id == r.DealId, ct);

        // A stranger gets the same 404 as a missing deal, so ids cannot be probed.
        if (deal is null || !deal.IsParticipant(userId)) return DealErrors.NotFound;

        return await DealMapper.DetailAsync(db, deal, userId, clock.UtcNow, ct, files);
    }
}
