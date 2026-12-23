using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Common.Models;
using Etamid.Domain.CompanyDeals;
using Etamid.SharedKernel;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.CompanyDeals;

/// <summary>
/// The company home screen (home-company.png): total entitlements, active
/// deal count, and the upcoming installments with their timing bucket.
///
/// Both roles count: a deal is "mine" when I created it OR I am its
/// counterparty. Before this, the screen was creator-only, so a
/// counterparty saw 0 / 0 / 0 while a deal was waiting for her answer.
///
/// Money meaning of each number:
/// - TotalEntitlements: what I am OWED — unpaid installments on Active
///   deals I CREATED. A counterparty owes money, so her entitlements are 0
///   until she creates a deal of her own.
/// - ActiveDealsCount: Active deals on either side.
/// - UpcomingInstallments: unpaid installments on Active deals on either
///   side, soonest first (top 10). The name shown is always the OTHER
///   company, so a counterparty sees the creator's name, not her own.
/// - Tab counts: the list tabs (new / active / completed); "new" counts
///   Pending deals where I am the counterparty (buyer) only — the same
///   buyer-only meaning as the list's tab=new, so a seller's sent pending
///   deals do not count here.
/// - NeedsAttentionCount: deals that need MY action right now — Pending
///   deals where I am the counterparty (accept/reject),
///   installments awaiting MY approval, and installments the counterparty
///   rejected that I can send for approval again.
/// </summary>
public sealed record CompanyUpcomingInstallmentDto(
    long InstallmentId, long DealId, long DealNumber, string DealTitle, string CounterpartyName,
    string? Label, decimal Amount, decimal DealTotal, DateOnly DueDate, string Bucket);

public sealed record CompanyDealsHomeDto(
    decimal TotalEntitlements, int ActiveDealsCount,
    IReadOnlyList<CompanyUpcomingInstallmentDto> UpcomingInstallments,
    int TabNewCount, int TabActiveCount, int TabCompletedCount, int NeedsAttentionCount);

public sealed record GetCompanyDealsHomeQuery : IRequest<Result<CompanyDealsHomeDto>>;

public sealed class GetCompanyDealsHomeHandler(IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<GetCompanyDealsHomeQuery, Result<CompanyDealsHomeDto>>
{
    public async Task<Result<CompanyDealsHomeDto>> Handle(GetCompanyDealsHomeQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;
        var today = DateOnly.FromDateTime(clock.UtcNow);

        // Deals visible to me: everything I created, plus deals sent to me
        // (submitted or later — never a draft, it was never sent to me).
        var visible = await db.CompanyDeals.AsNoTracking()
            .Where(d => d.CreatorUserId == userId
                || (d.CounterpartyUserId == userId && d.Status != CompanyDealStatus.Draft))
            .Select(d => new
            {
                d.Id, d.Number, d.Title, d.CounterpartyName, d.TotalAmount, d.Status,
                d.CreatorUserId, d.CounterpartyUserId
            })
            .ToListAsync(ct);

        var active = visible.Where(d => d.Status == CompanyDealStatus.Active).ToList();
        var activeById = active.ToDictionary(d => d.Id);
        var activeIds = active.Select(d => d.Id).ToList();

        // Unpaid = not yet released to the creator. (A funded-but-unapproved
        // installment is still unpaid: the money sits in escrow, not in the
        // creator's wallet.)
        var installments = activeIds.Count == 0 ? []
            : await db.PaymentInstallments.AsNoTracking()
                .Where(i => activeIds.Contains(i.CompanyDealId) && i.Status != InstallmentStatus.Paid)
                .OrderBy(i => i.DueDate).ThenBy(i => i.Order)
                .ToListAsync(ct);

        var createdActiveIds = active.Where(d => d.CreatorUserId == userId).Select(d => d.Id).ToHashSet();
        var totalEntitlements = installments.Where(i => createdActiveIds.Contains(i.CompanyDealId)).Sum(i => i.Amount);

        // The row title is always the OTHER company: a counterparty sees the
        // creator's name, not her own typed name.
        var creatorIds = active.Select(d => d.CreatorUserId).Distinct().ToList();
        var creatorNames = creatorIds.Count == 0 ? new Dictionary<long, string>()
            : await db.Users.AsNoTracking()
                .Where(u => creatorIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var upcoming = installments.Take(10).Select(i =>
        {
            var deal = activeById[i.CompanyDealId];
            var otherName = deal.CreatorUserId == userId
                ? deal.CounterpartyName
                : creatorNames.TryGetValue(deal.CreatorUserId, out var creatorName) ? creatorName : deal.CounterpartyName;
            return new CompanyUpcomingInstallmentDto(
                i.Id, deal.Id, deal.Number, deal.Title, otherName,
                i.Label, i.Amount, deal.TotalAmount, i.DueDate, BucketOf(i.DueDate, today));
        }).ToList();

        // Deals that need MY action right now; pending-for-me is also the
        // "new" tab count (buyer-only, matching the list).
        var pendingForMe = visible.Count(d => d.CounterpartyUserId == userId && d.Status == CompanyDealStatus.Pending);
        var tabNewCount = pendingForMe;
        var tabActiveCount = active.Count;
        var tabCompletedCount = visible.Count(d => d.Status == CompanyDealStatus.Completed);
        var awaitingApprovalForMe = installments.Count(i =>
            activeById[i.CompanyDealId].CounterpartyUserId == userId
            && i.Status == InstallmentStatus.AwaitingApproval);
        var rejectedForMe = installments.Count(i =>
            activeById[i.CompanyDealId].CreatorUserId == userId
            && i.Status == InstallmentStatus.Rejected);
        var needsAttentionCount = pendingForMe + awaitingApprovalForMe + rejectedForMe;

        return new CompanyDealsHomeDto(totalEntitlements, active.Count, upcoming,
            tabNewCount, tabActiveCount, tabCompletedCount, needsAttentionCount);
    }

    // Bucket rule, derived from the design's home-company sample (screen
    // date ≈ the deal start date 20/9/2026): due in 25 days → في موعدها,
    // 56 days → في موعدها, 86 days → قريبة, 117 days → قادمة. Past-due
    // unpaid installments are "overdue" (متأخرة) — an extra bucket the
    // design's three labels do not cover.
    internal static string BucketOf(DateOnly dueDate, DateOnly today)
    {
        var days = dueDate.DayNumber - today.DayNumber;
        if (days < 0) return "overdue";
        if (days <= 60) return "on_time";
        if (days <= 90) return "soon";
        return "upcoming";
    }
}


/// <summary>
/// "View all" behind the home screen's upcoming installments: the same
/// rows as the home top 10 (unpaid installments on Active deals on either
/// side, other company's name, timing bucket, soonest first), all of them,
/// paged like the company-deals list.
/// </summary>
public sealed record GetCompanyUpcomingInstallmentsQuery(int Page = 1, int PageSize = 20)
    : IRequest<Result<PagedResult<CompanyUpcomingInstallmentDto>>>;

public sealed class GetCompanyUpcomingInstallmentsHandler(
    IApplicationDbContext db, ICurrentUser currentUser, IClock clock)
    : IRequestHandler<GetCompanyUpcomingInstallmentsQuery, Result<PagedResult<CompanyUpcomingInstallmentDto>>>
{
    public async Task<Result<PagedResult<CompanyUpcomingInstallmentDto>>> Handle(
        GetCompanyUpcomingInstallmentsQuery r, CancellationToken ct)
    {
        if (currentUser.UserId is not { } userId) return CommonErrors.Unauthorized;
        var today = DateOnly.FromDateTime(clock.UtcNow);
        var page = Math.Max(r.Page, 1);
        var pageSize = Math.Clamp(r.PageSize, 1, 50);

        var active = await db.CompanyDeals.AsNoTracking()
            .Where(d => d.Status == CompanyDealStatus.Active
                && (d.CreatorUserId == userId || d.CounterpartyUserId == userId))
            .Select(d => new
            {
                d.Id, d.Number, d.Title, d.CounterpartyName, d.TotalAmount,
                d.CreatorUserId, d.CounterpartyUserId
            })
            .ToListAsync(ct);
        var activeById = active.ToDictionary(d => d.Id);
        var activeIds = active.Select(d => d.Id).ToList();

        var query = db.PaymentInstallments.AsNoTracking()
            .Where(i => activeIds.Contains(i.CompanyDealId) && i.Status != InstallmentStatus.Paid)
            .OrderBy(i => i.DueDate).ThenBy(i => i.Order).ThenBy(i => i.Id);
        var total = await query.CountAsync(ct);
        var installments = await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        // The row title is always the OTHER company (same rule as home).
        var creatorIds = installments.Select(i => activeById[i.CompanyDealId].CreatorUserId)
            .Distinct().ToList();
        var creatorNames = creatorIds.Count == 0 ? new Dictionary<long, string>()
            : await db.Users.AsNoTracking()
                .Where(u => creatorIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        var items = installments.Select(i =>
        {
            var deal = activeById[i.CompanyDealId];
            var otherName = deal.CreatorUserId == userId
                ? deal.CounterpartyName
                : creatorNames.TryGetValue(deal.CreatorUserId, out var creatorName) ? creatorName : deal.CounterpartyName;
            return new CompanyUpcomingInstallmentDto(
                i.Id, deal.Id, deal.Number, deal.Title, otherName,
                i.Label, i.Amount, deal.TotalAmount, i.DueDate,
                GetCompanyDealsHomeHandler.BucketOf(i.DueDate, today));
        }).ToList();

        return new PagedResult<CompanyUpcomingInstallmentDto>(items, page, pageSize, total);
    }
}
