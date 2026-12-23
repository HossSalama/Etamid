using Etamid.Application.AdminAuth;
using Etamid.Domain.Admin;
using Etamid.Application.Common.Errors;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Common.Models;
using Etamid.Application.Deals.Services;
using Etamid.Application.Notifications;
using Etamid.Domain.CompanyDeals;
using Etamid.Domain.Deals;
using Etamid.Domain.Money;
using Etamid.Domain.Notifications;
using Etamid.SharedKernel;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.CompanyDeals;

// ---------- Scheduled work (system, never exposed over HTTP except via the worker) ----------

public sealed record CompanyMaintenanceDto(int OverdueCount, int PenaltiesAppliedCount);

public sealed record RunCompanyInstallmentMaintenanceCommand : IRequest<Result<CompanyMaintenanceDto>>;

public sealed class RunCompanyInstallmentMaintenanceHandler(IApplicationDbContext db, IClock clock, NotificationService notifications)
    : IRequestHandler<RunCompanyInstallmentMaintenanceCommand, Result<CompanyMaintenanceDto>>
{
    public async Task<Result<CompanyMaintenanceDto>> Handle(RunCompanyInstallmentMaintenanceCommand request, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow);
        var now = clock.UtcNow;

        // Only Active deals, only installments nobody has paid for yet: a
        // funded installment is not late even if its approval is still open —
        // the payer paid on time, so no penalty can attach to it.
        var candidates = await db.PaymentInstallments
            .Where(i => i.Status == InstallmentStatus.Scheduled || i.Status == InstallmentStatus.Rejected
                || i.Status == InstallmentStatus.AwaitingApproval || i.Status == InstallmentStatus.Approved || i.Status == InstallmentStatus.Overdue)
            .Join(db.CompanyDeals.Where(d => d.Status == CompanyDealStatus.Active),
                i => i.CompanyDealId, d => d.Id, (i, d) => new { Installment = i, Deal = d })
            .Where(x => x.Installment.DueDate < today)
            .ToListAsync(ct);

        // The deadline pass below needs its own candidates (approval requests
        // waiting on an answer, whatever their due date): loaded up front so
        // the three passes share one funded/penalty snapshot.
        var deadlineCandidates = await db.PaymentInstallments
            .Where(i => i.Status == InstallmentStatus.AwaitingApproval && i.ApprovalDeadlineAt != null)
            .Join(db.CompanyDeals.Where(d => d.Status == CompanyDealStatus.Active),
                i => i.CompanyDealId, d => d.Id, (i, d) => new { Installment = i, Deal = d })
            .ToListAsync(ct);

        // Id lists are materialized first: EF cannot translate a Select over
        // an in-memory list inside a query, but it can translate Contains
        // over a plain list.
        var candidateIds = candidates.Select(x => x.Installment.Id)
            .Concat(deadlineCandidates.Select(x => x.Installment.Id)).Distinct().ToList();
        var fundedIds = candidateIds.Count == 0 ? new HashSet<long>()
            : (await db.Payments.AsNoTracking()
                .Where(p => p.InstallmentId != null && candidateIds.Contains(p.InstallmentId.Value)
                    && p.Status == PaymentStatus.Succeeded)
                .Select(p => p.InstallmentId!.Value).ToListAsync(ct)).ToHashSet();

        var existingPenalties = candidateIds.Count == 0 ? new HashSet<long>()
            : (await db.PenaltyCharges.AsNoTracking()
                .Where(p => candidateIds.Contains(p.InstallmentId))
                .Select(p => p.InstallmentId).ToListAsync(ct)).ToHashSet();

        var overdue = 0;
        var penalties = 0;

        // ---- Pass 1: overdue + the overdue penalty (existing behaviour) ----
        foreach (var candidate in candidates)
        {
            var installment = candidate.Installment;
            var deal = candidate.Deal;
            if (fundedIds.Contains(installment.Id)) continue;

            // An open approval request is not undone by the due date passing:
            // the counterparty can still approve late, and a request made on
            // an overdue installment would be pointless if the next run
            // flipped it straight back. Same principle as pass 3, which
            // keeps AwaitingApproval open past the response deadline.
            if (installment.Status != InstallmentStatus.Overdue
                && installment.Status != InstallmentStatus.PenaltyApplied
                && installment.Status != InstallmentStatus.AwaitingApproval)
            {
                installment.Status = InstallmentStatus.Overdue;
                overdue++;

                // The payer is late: the counterparty (funder) is the one who must act.
                if (deal.CounterpartyUserId is { } payerId)
                    notifications.Create(payerId, NotificationType.PaymentDue,
                        "NOTIF_PAYMENT_DUE_TITLE", "NOTIF_PAYMENT_DUE_BODY",
                        installment.Label ?? deal.Title, companyDealId: deal.Id, installmentId: installment.Id);
            }

            // One penalty per installment (unique index): past due date +
            // grace days, and only when the deal carries a penalty percent.
            // The charge is a recorded debt; it is settled only when the
            // payer funds amount + penalty (see CompanyEscrowService).
            var percent = deal.PenaltyPercent;
            if (percent is null or <= 0m) continue;
            if (existingPenalties.Contains(installment.Id)) continue;
            if (installment.DueDate.AddDays(deal.PenaltyGraceDays) >= today) continue;

            var daysLate = today.DayNumber - installment.DueDate.DayNumber;
            // The design's penalty clause reads "% of the total value": the
            // base is the DEAL total, not the late installment. On the
            // design's sample (total 2,450,000 at 5%) that is 122,500.
            var amount = decimal.Round(deal.TotalAmount * percent.Value / 100m, 2);
            if (amount <= 0m) continue;

            db.PenaltyCharges.Add(new PenaltyCharge
            {
                InstallmentId = installment.Id,
                CompanyDealId = deal.Id,
                PenaltyPercent = percent.Value,
                BaseAmount = deal.TotalAmount,
                PenaltyAmount = amount,
                DaysLate = daysLate,
                AppliedAt = now,
                Status = PenaltyStatus.Applied
            });
            existingPenalties.Add(installment.Id);
            // An open approval request keeps its status: the penalty attaches
            // to it (like pass 3), it does not cancel it.
            if (installment.Status != InstallmentStatus.AwaitingApproval)
                installment.Status = InstallmentStatus.PenaltyApplied;
            penalties++;

            // The penalty is owed to the harmed party — the creator (payee) — not the platform.
            notifications.Create(deal.CreatorUserId, NotificationType.Penalty,
                "NOTIF_PENALTY_TITLE", "NOTIF_PENALTY_BODY",
                installment.Label ?? deal.Title, companyDealId: deal.Id, installmentId: installment.Id);
        }

        // ---- Pass 2: automatic approval request ----
        // The design's step 3 sends the approval request when the send-day
        // arrives (due date minus the days the creator set) — it is not a
        // manual step. Scheduled only, Active deals only. When the creator
        // set no send-day (null) the request still goes out automatically
        // 7 days before the due date, so the seller never has to send it
        // manually (the manual endpoint stays for asking earlier/late).
        // The status change itself makes the pass idempotent, and a
        // deal accepted late is caught up by the next run because its
        // send-day is already past. Pass 1 already flipped any past-due
        // Scheduled installment to Overdue, so this pass only ever fires
        // while the due date is still ahead.
        var autoCandidates = await db.PaymentInstallments
            .Where(i => i.Status == InstallmentStatus.Scheduled)
            .Join(db.CompanyDeals.Where(d => d.Status == CompanyDealStatus.Active),
                i => i.CompanyDealId, d => d.Id, (i, d) => new { Installment = i, Deal = d })
            .ToListAsync(ct);
        foreach (var candidate in autoCandidates)
        {
            var installment = candidate.Installment;
            var deal = candidate.Deal;
            if (installment.Status != InstallmentStatus.Scheduled) continue;
            if (installment.DueDate.AddDays(-(deal.ApprovalSendDaysBefore ?? 7)) > today) continue;

            installment.Status = InstallmentStatus.AwaitingApproval;
            installment.ApprovalRequestedAt = now;
            installment.ApprovalDeadlineAt = now.AddDays(deal.ApprovalResponseDays ?? 7);

            // Same notification as the manual request-approval.
            if (deal.CounterpartyUserId is { } counterpartyId)
                notifications.Create(counterpartyId, NotificationType.PaymentApproval,
                    "NOTIF_PAYMENT_APPROVAL_TITLE", "NOTIF_PAYMENT_APPROVAL_BODY",
                    installment.Label ?? deal.Title, companyDealId: deal.Id, installmentId: installment.Id);
        }

        // ---- Pass 3: response-deadline penalty ----
        // The response deadline is the enforcement: when it passes with no
        // answer from the counterparty, the penalty clause applies — same
        // percent of the same total as the overdue penalty. The installment
        // STAYS AwaitingApproval so the counterparty can still approve late,
        // now with the penalty attached. One penalty per installment (the
        // shared existingPenalties set keeps this pass and the overdue pass
        // from ever double-charging). A funded installment is never charged:
        // the payer already paid, and a penalty settles only through funding.
        foreach (var candidate in deadlineCandidates)
        {
            var installment = candidate.Installment;
            var deal = candidate.Deal;
            if (installment.Status != InstallmentStatus.AwaitingApproval) continue;
            if (installment.ApprovalDeadlineAt is not { } deadline || deadline >= now) continue;
            if (fundedIds.Contains(installment.Id)) continue;

            var percent = deal.PenaltyPercent;
            if (percent is null or <= 0m) continue;
            if (existingPenalties.Contains(installment.Id)) continue;

            var amount = decimal.Round(deal.TotalAmount * percent.Value / 100m, 2);
            if (amount <= 0m) continue;

            db.PenaltyCharges.Add(new PenaltyCharge
            {
                InstallmentId = installment.Id,
                CompanyDealId = deal.Id,
                PenaltyPercent = percent.Value,
                BaseAmount = deal.TotalAmount,
                PenaltyAmount = amount,
                DaysLate = today.DayNumber - DateOnly.FromDateTime(deadline).DayNumber,
                AppliedAt = now,
                Status = PenaltyStatus.Applied
            });
            existingPenalties.Add(installment.Id);
            penalties++;

            notifications.Create(deal.CreatorUserId, NotificationType.Penalty,
                "NOTIF_PENALTY_TITLE", "NOTIF_PENALTY_BODY",
                installment.Label ?? deal.Title, companyDealId: deal.Id, installmentId: installment.Id);
        }

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;
        return new CompanyMaintenanceDto(overdue, penalties);
    }
}

// ---------- Operator: list penalties ----------
// Cycle 9 phase 2: gated by an AdminJwt identity plus a database-checked permission.

public sealed record ListCompanyPenaltiesQuery(string? Status, int Page = 1, int PageSize = 20)
    : IRequest<Result<PagedResult<CompanyPenaltyAdminDto>>>;

public sealed class ListCompanyPenaltiesHandler(IApplicationDbContext db, AdminAccessService access)
    : IRequestHandler<ListCompanyPenaltiesQuery, Result<PagedResult<CompanyPenaltyAdminDto>>>
{
    public async Task<Result<PagedResult<CompanyPenaltyAdminDto>>> Handle(ListCompanyPenaltiesQuery r, CancellationToken ct)
    {
        var guard = await access.RequireOperatorAsync(AdminPermissionCodes.PenaltiesView, ct);
        if (guard.IsFailure) return guard.Error;

        PenaltyStatus? status = null;
        if (!string.IsNullOrWhiteSpace(r.Status))
        {
            if (!Enum.TryParse<PenaltyStatus>(r.Status, ignoreCase: true, out var parsed))
                return Error.Validation("INVALID_VALUE", "status");
            status = parsed;
        }

        var page = Math.Max(r.Page, 1);
        var pageSize = Math.Clamp(r.PageSize, 1, 50);
        var query = db.PenaltyCharges.AsNoTracking();
        if (status is not null) query = query.Where(p => p.Status == status);
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(p => p.AppliedAt).ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);

        var dealIds = items.Select(p => p.CompanyDealId).Distinct().ToList();
        var titles = await db.CompanyDeals.AsNoTracking()
            .Where(d => dealIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Title, ct);
        var installmentIds = items.Select(p => p.InstallmentId).Distinct().ToList();
        var labels = await db.PaymentInstallments.AsNoTracking()
            .Where(i => installmentIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Label, ct);

        var dtos = items.Select(p => new CompanyPenaltyAdminDto(
            p.Id, p.CompanyDealId, titles.GetValueOrDefault(p.CompanyDealId, string.Empty),
            p.InstallmentId, labels.GetValueOrDefault(p.InstallmentId),
            p.PenaltyPercent, p.BaseAmount, p.PenaltyAmount, p.DaysLate,
            ApiNames.Of(p.Status), p.WaiverReason, p.AppliedAt)).ToList();
        return new PagedResult<CompanyPenaltyAdminDto>(dtos, page, pageSize, total);
    }
}

// ---------- Operator: waive penalty ----------

public sealed record WaiveCompanyPenaltyCommand(long PenaltyId, string Reason) : IRequest<Result<CompanyPenaltyDto>>;

public sealed class WaiveCompanyPenaltyValidator : AbstractValidator<WaiveCompanyPenaltyCommand>
{
    public WaiveCompanyPenaltyValidator()
        => RuleFor(x => x.Reason).NotEmpty().WithErrorCode("REQUIRED").MaximumLength(300).WithErrorCode("TOO_LONG");
}

public sealed class WaiveCompanyPenaltyHandler(IApplicationDbContext db, AdminAccessService access, AdminAuditService audit)
    : IRequestHandler<WaiveCompanyPenaltyCommand, Result<CompanyPenaltyDto>>
{
    public async Task<Result<CompanyPenaltyDto>> Handle(WaiveCompanyPenaltyCommand r, CancellationToken ct)
    {
        var guard = await access.RequireOperatorAsync(AdminPermissionCodes.PenaltiesWaive, ct);
        if (guard.IsFailure) return guard.Error;
        var admin = guard.Value;

        var penalty = await db.PenaltyCharges.FirstOrDefaultAsync(p => p.Id == r.PenaltyId, ct);
        if (penalty is null) return CompanyDealErrors.PenaltyNotFound;
        if (penalty.Status != PenaltyStatus.Applied) return CompanyDealErrors.InvalidState;

        var before = penalty.Status;
        penalty.Status = PenaltyStatus.Waived;
        penalty.WaiverReason = r.Reason;
        penalty.WaivedByAdminId = admin.Id;

        // The installment is still owed, just without the penalty: it goes
        // back to Overdue so a later funding covers the plain amount.
        var installment = await db.PaymentInstallments.FirstOrDefaultAsync(i => i.Id == penalty.InstallmentId, ct);
        if (installment is not null && installment.Status == InstallmentStatus.PenaltyApplied)
            installment.Status = InstallmentStatus.Overdue;

        audit.Record(AuditActorType.Admin, admin.Id, "admin.penalty.waive", "PenaltyCharge", penalty.Id,
            new { status = before.ToString() }, new { status = penalty.Status.ToString(), reason = r.Reason });

        var saved = await db.SaveGuardedAsync(ct);
        if (saved.IsFailure) return saved.Error;
        return new CompanyPenaltyDto(
            penalty.Id, penalty.InstallmentId, penalty.PenaltyPercent, penalty.BaseAmount, penalty.PenaltyAmount,
            penalty.DaysLate, ApiNames.Of(penalty.Status), penalty.WaiverReason, penalty.AppliedAt);
    }
}
