using Etamid.Application.Common;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Common.Models;
using Etamid.Application.Deals.Queries;
using Etamid.Application.Identity.Validation;
using Etamid.Domain.Files;
using Etamid.Domain.Identity;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Commands;

public sealed record StoreDto(
    long Id, string Name, long? CategoryId, string? Category, string? BannerUrl, decimal Rating, int SuccessfulDeals,
    string? BannerFileId = null);

internal static class StoreMapper
{
    public static async Task<StoreDto> BuildAsync(
        IApplicationDbContext db, IFileUrlResolver urls, StoreProfile store, CancellationToken ct)
    {
        string? category = null;
        if (store.CategoryId is { } categoryId)
        {
            var lookup = await db.Lookups.AsNoTracking().FirstOrDefaultAsync(l => l.Id == categoryId, ct);
            if (lookup is not null) category = LanguageHelper.Pick(lookup.NameAr, lookup.NameEn);
        }

        string? banner = null;
        string? bannerFileId = null;
        if (store.BannerFileId is { } bannerId)
        {
            var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == bannerId, ct);
            banner = urls.Resolve(file);
            bannerFileId = file?.PublicId.ToString();
        }

        return new StoreDto(store.UserId, store.StoreName, store.CategoryId, category, banner, store.RatingAvg, store.SuccessfulDeals, bannerFileId);
    }
}

/// <summary>
/// A seller's public store page: everything except their deals — banner, name,
/// category, rating and successful deals. A seller without a profile still gets
/// a page (their account name, zero rating), so every seller link works;
/// only an unknown seller id is a 404.
/// </summary>
public sealed record SellerStoreDto(
    long SellerId, string SellerName, string? AvatarUrl, bool NafathVerified, string SellerWhatsapp, string? StoreName, long? CategoryId, string? Category,
    string? BannerUrl, decimal RatingAvg, int RatingCount, int SuccessfulDeals);

/// <summary>
/// One call for a seller's whole store page: the store itself plus its
/// visible reviews, paged. Returned by the reviews endpoint
/// (GET /api/v1/sellers/{id}/reviews) under the name "store page".
/// </summary>
public sealed record StorePageDto(SellerStoreDto Store, PagedResult<SellerReviewDto> Reviews);

/// <summary>
/// The store section of a seller's page, shared by the store endpoint and
/// the store-page (reviews) endpoint: the seller, their avatar and WhatsApp,
/// plus the store profile when one exists — a seller without a profile still
/// gets a page with their account name and zero rating. Null when the seller
/// id is unknown.
/// </summary>
internal static class SellerStoreLoader
{
    public static async Task<SellerStoreDto?> BuildAsync(
        IApplicationDbContext db, IFileUrlResolver urls, long sellerId, CancellationToken ct)
    {
        var seller = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == sellerId, ct);
        if (seller is null) return null;

        // The seller's avatar: same resolver as the banner, null when they never uploaded one.
        string? avatarUrl = null;
        if (seller.AvatarFileId is { } avatarId)
            avatarUrl = urls.Resolve(await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == avatarId, ct));

        var profile = await db.StoreProfiles.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == sellerId, ct);
        if (profile is null)
            return new SellerStoreDto(
                sellerId, seller.Name, avatarUrl, seller.NafathVerified, seller.PhoneNormalized, null, null, null, null, 0m, 0, 0);

        var built = await StoreMapper.BuildAsync(db, urls, profile, ct);
        return new SellerStoreDto(
            sellerId, seller.Name, avatarUrl, seller.NafathVerified, seller.PhoneNormalized, built.Name, built.CategoryId, built.Category, built.BannerUrl,
            built.Rating, profile.RatingCount, built.SuccessfulDeals);
    }
}

public sealed record GetSellerStoreQuery(long SellerId) : IRequest<Result<SellerStoreDto>>;

public sealed class GetSellerStoreHandler(IApplicationDbContext db, ICurrentUser currentUser, IFileUrlResolver urls)
    : IRequestHandler<GetSellerStoreQuery, Result<SellerStoreDto>>
{
    public async Task<Result<SellerStoreDto>> Handle(GetSellerStoreQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } _) return CommonErrors.Unauthorized;

        var store = await SellerStoreLoader.BuildAsync(db, urls, r.SellerId, ct);
        return store is null ? CommonErrors.NotFound : Result.Success(store);
    }
}

public sealed record GetMyStoreQuery : IRequest<Result<StoreDto?>>;

public sealed class GetMyStoreHandler(IApplicationDbContext db, ICurrentUser currentUser, IFileUrlResolver urls)
    : IRequestHandler<GetMyStoreQuery, Result<StoreDto?>>
{
    public async Task<Result<StoreDto?>> Handle(GetMyStoreQuery request, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var store = await db.StoreProfiles.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (store is null) return Result.Success<StoreDto?>(null);

        return Result.Success<StoreDto?>(await StoreMapper.BuildAsync(db, urls, store, ct));
    }
}

public sealed record SaveMyStoreCommand(string StoreName, long? CategoryId, string? BannerFileId) : IRequest<Result<StoreDto?>>;

public sealed class SaveMyStoreValidator : AbstractValidator<SaveMyStoreCommand>
{
    public SaveMyStoreValidator()
    {
        RuleFor(x => x.StoreName).MustBeRequired(150);
        RuleFor(x => x.BannerFileId!)
            .Must(v => Guid.TryParse(v, out _)).WithErrorCode("INVALID_VALUE")
            .When(x => !string.IsNullOrWhiteSpace(x.BannerFileId));
    }
}

public sealed class SaveMyStoreHandler(IApplicationDbContext db, ICurrentUser currentUser, IFileUrlResolver urls)
    : IRequestHandler<SaveMyStoreCommand, Result<StoreDto?>>
{
    public async Task<Result<StoreDto?>> Handle(SaveMyStoreCommand r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        if (r.CategoryId is { } categoryId &&
            !await db.Lookups.AnyAsync(l => l.Id == categoryId && l.Type == "store_category" && l.IsActive, ct))
            return Error.Validation("INVALID_VALUE", "categoryId");

        StoredFile? banner = null;
        if (!string.IsNullOrWhiteSpace(r.BannerFileId))
        {
            var publicId = Guid.Parse(r.BannerFileId);
            banner = await db.Files.FirstOrDefaultAsync(
                f => f.PublicId == publicId && f.OwnerUserId == userId && f.Status != FileStatus.Deleted, ct);
            if (banner is null || !banner.ContentType.StartsWith("image/", StringComparison.Ordinal))
                return Error.Validation("INVALID_VALUE", "bannerFileId");
        }

        var store = await db.StoreProfiles.FirstOrDefaultAsync(s => s.UserId == userId, ct);
        if (store is null)
        {
            store = new StoreProfile { UserId = userId };
            db.StoreProfiles.Add(store);
        }

        store.StoreName = r.StoreName.Trim();
        store.CategoryId = r.CategoryId;
        store.BannerFileId = banner?.Id;
        if (banner is not null) banner.Status = FileStatus.Attached;

        await db.SaveChangesAsync(ct);
        return Result.Success<StoreDto?>(await StoreMapper.BuildAsync(db, urls, store, ct));
    }
}
