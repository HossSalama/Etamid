using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Domain.CompanyDeals;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.CompanyDeals;

/// <summary>
/// The company home screen (home-company.png): total entitlements, active
/// deal count, and the upcoming installments with their timing bucket.
/// Creator perspective only: the deals this company created and is owed for.
/// </summary>
public sealed record CompanyUpcomingInstallmentDto(
    long InstallmentId, long DealId, long DealNumber, string DealTitle, string CounterpartyName,
    string? Label, decimal Amount, decimal DealTotal, DateOnly DueDate, string Bucket);

public sealed record CompanyDealsHomeDto(
    decimal TotalEntitlements, int ActiveDealsCount,
    IReadOnlyList<CompanyUpcomingInstallmentDto> UpcomingInstallments);

public sealed record GetCompanyDealsHomeQuery : IRequest<Result<CompanyDealsHomeDto>>;

public sealed class GetCompanyDealsHomeHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<GetCompanyDealsHomeQuery, Result<CompanyDealsHomeDto>>
{
    public async Task<Result<CompanyDealsHomeDto>> Handle(GetCompanyDealsHomeQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;
        var today = DateOnly.FromDateTime(clock.UtcNow);

        var deals = await db.CompanyDeals.AsNoTracking()
            .Where(d => d.CreatorUserId == userId && d.Status == CompanyDealStatus.Active)
            .Select(d => new { d.Id, d.Number, d.Title, d.CounterpartyName, d.TotalAmount })
            .ToListAsync(ct);
        var dealIds = deals.Select(d => d.Id).ToList();

        // Unpaid = not yet released to the creator. (A funded-but-unapproved
        // installment is still unpaid: the money sits in escrow, not in the
        // creator's wallet.)
        var installments = dealIds.Count == 0 ? []
            : await db.PaymentInstallments.AsNoTracking()
                .Where(i => dealIds.Contains(i.CompanyDealId) && i.Status != InstallmentStatus.Paid)
                .OrderBy(i => i.DueDate).ThenBy(i => i.Order)
                .ToListAsync(ct);

        var upcoming = installments.Take(10).Select(i =>
        {
            var deal = deals.First(d => d.Id == i.CompanyDealId);
            return new CompanyUpcomingInstallmentDto(
                i.Id, deal.Id, deal.Number, deal.Title, deal.CounterpartyName,
                i.Label, i.Amount, deal.TotalAmount, i.DueDate, BucketOf(i.DueDate, today));
        }).ToList();

        return new CompanyDealsHomeDto(installments.Sum(i => i.Amount), deals.Count, upcoming);
    }

    // Bucket rule, derived from the design's home-company sample (screen
    // date ≈ the deal start date 20/9/2026): due in 25 days → في موعدها,
    // 56 days → في موعدها, 86 days → قريبة, 117 days → قادمة. Past-due
    // unpaid installments are "overdue" (متأخرة) — an extra bucket the
    // design's three labels do not cover.
    private static string BucketOf(DateOnly dueDate, DateOnly today)
    {
        var days = dueDate.DayNumber - today.DayNumber;
        if (days < 0) return "overdue";
        if (days <= 60) return "on_time";
        if (days <= 90) return "soon";
        return "upcoming";
    }
}
