using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals;
using Etamid.Domain.Identity;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Identity.Queries;

/// <summary>
/// Seller preview before creating a deal, for the buyer phone-or-code field.
/// Partial match on phone or public code — typing two digits (or two code
/// characters) returns a short list (max 20), not one exact hit. The caller
/// is excluded, and the response deliberately contains no phone or email.
/// The seller id is included so the preview can link to the seller's store.
/// When CompanyOnly is set (company-deal wizard), only companies match.
/// NOTE: this used to be an exact lookup (partial queries returned nothing,
/// so accounts could not be enumerated by guessing). That protection is
/// deliberately dropped by owner decision 2026-12-02 — the field is a live
/// search now. The bound is the 20-result cap plus no phone/email in the
/// response. Deal creation itself still resolves the counterparty exactly
/// (FindByPhoneOrCodeAsync), untouched by this change.
/// </summary>
public sealed record LookupSellerQuery(string Q, bool CompanyOnly = false) : IRequest<Result<IReadOnlyList<CounterpartyDto>>>;

public sealed class LookupSellerValidator : AbstractValidator<LookupSellerQuery>
{
    public LookupSellerValidator()
    {
        RuleFor(x => x.Q).NotEmpty().WithErrorCode("REQUIRED").MinimumLength(2).WithErrorCode("INVALID_VALUE").MaximumLength(50).WithErrorCode("TOO_LONG");
    }
}

public sealed class LookupSellerHandler(
    IApplicationDbContext db, ICurrentUser currentUser, IFileUrlResolver files)
    : IRequestHandler<LookupSellerQuery, Result<IReadOnlyList<CounterpartyDto>>>
{
    public async Task<Result<IReadOnlyList<CounterpartyDto>>> Handle(LookupSellerQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;

        var q = r.Q.Trim();
        var digits = new string(q.Where(char.IsAsciiDigit).ToArray());
        // Phone fragments: the stored number is E164 (+9665...); a local
        // fragment starting with 0 translates to its 966 form.
        var phoneFragment = digits.Length == 0 ? null
            : digits.StartsWith('0') ? "966" + digits[1..] : digits;

        var users = await db.Users.AsNoTracking()
            .Where(u => u.Status == AccountStatus.Active && u.DeletedAt == null && u.Id != userId)
            .Where(u => !r.CompanyOnly || u.Type == UserType.Company)
            .Where(u => (phoneFragment != null && u.PhoneNormalized.Contains(phoneFragment))
                || u.Code.Contains(q))
            .OrderBy(u => u.Name)
            .Take(20)
            .ToListAsync(ct);

        var result = new List<CounterpartyDto>();
        foreach (var seller in users)
        {
            var store = await db.StoreProfiles.AsNoTracking()
                .FirstOrDefaultAsync(s => s.UserId == seller.Id, ct);

            string? avatarUrl = null;
            if (seller.AvatarFileId is { } avatarId)
                avatarUrl = files.Resolve(await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == avatarId, ct));

            result.Add(new CounterpartyDto(
                seller.Name, seller.Code, store?.StoreName, avatarUrl,
                seller.EmailVerifiedAt is not null, seller.NafathVerified,
                store?.RatingAvg ?? 0m, store?.SuccessfulDeals ?? 0, seller.Id));
        }
        return result;
    }
}

