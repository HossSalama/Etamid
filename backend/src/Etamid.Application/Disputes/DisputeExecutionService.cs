using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals.Services;
using Etamid.Domain.Deals;
using Etamid.Domain.Disputes;
using Etamid.Domain.Identity;
using Etamid.Domain.Money;
using Etamid.Domain.Support;
using Etamid.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Etamid.Application.Disputes;

/// <summary>
/// Executes a dispute decision (or an accepted settlement) against the escrow hold.
/// The money moves in the same unit of work as the deal/dispute transitions, and a
/// replayed execution is impossible: the dispute closes in the same save, and the
/// ledger carries an idempotency key per deal.
/// </summary>
public sealed class DisputeExecutionService(IApplicationDbContext db, EscrowLedgerService ledger, IClock clock)
{
    public async Task<Result<DisputeExecutionDto>> ExecuteAsync(
        Deal deal, Dispute dispute, DisputeResolution resolution, int? sellerPercent, CreatedByType createdBy, CancellationToken ct,
        DisputeStatus finalStatus = DisputeStatus.Closed)
    {
        if (!DisputeMapper.IsOpen(dispute.Status)) return DisputeErrors.AlreadyResolved;
        // Since Dec 2026 a dispute no longer moves the deal: it stays Inspection or
        // Released while open (old rows are still Disputed). What marks a disputed
        // deal is IsDisputed, not the status.
        if (deal.Status is not (DealStatus.Inspection or DealStatus.Released or DealStatus.Disputed) || !deal.IsDisputed)
            return DisputeErrors.InvalidState;
        if (!deal.IsContractIntact()) return DealErrors.ContractTampered;

        var hold = await db.EscrowHolds.FirstOrDefaultAsync(h => h.DealId == deal.Id, ct);
        if (hold is null || (hold.Status != EscrowStatus.FrozenDispute && hold.Status != EscrowStatus.Released))
            return DealErrors.EscrowNotHeld;

        // A dispute opened after completion finds the escrow already released.
        var postRelease = hold.Status == EscrowStatus.Released;

        var now = clock.UtcNow;
        var fee = deal.FeeAmount ?? 0m;

        // The seller's share of the deal amount (the whole amount, nothing, or the agreed percent).
        decimal sellerShare;
        switch (resolution)
        {
            case DisputeResolution.ReleaseSeller:
                sellerShare = deal.Amount;
                break;
            case DisputeResolution.RefundBuyer:
                sellerShare = 0m;
                break;
            case DisputeResolution.Partial:
                if (sellerPercent is not { } pct || pct is < 1 or > 99)
                    return Error.Validation("INVALID_VALUE", "sellerPercent");
                sellerShare = decimal.Round(deal.Amount * pct / 100m, 2);
                break;
            default:
                return Error.Validation("INVALID_VALUE", "resolution");
        }

        // Wallets are created first: those saves must not carry half-applied deal changes.
        Wallet? sellerWallet = null;
        Wallet? buyerWallet = null;
        // Post-release the seller wallet is needed even on a full refund (sellerShare 0):
        // the refund is debited from it.
        if (sellerShare > 0 || postRelease) sellerWallet = await ledger.GetOrCreateWalletAsync(deal.SellerId, ct);
        if (sellerShare < deal.Amount) buyerWallet = await ledger.GetOrCreateWalletAsync(deal.BuyerId, ct);
        await ledger.EnsurePlatformAccountsAsync(ct);

        var reason = resolution == DisputeResolution.RefundBuyer ? ReleaseReason.DisputeBuyer : ReleaseReason.DisputeSeller;

        // A dispute opened after completion finds the escrow already released: the
        // agreement executes wallet to wallet (the seller gives the money back),
        // never out of the empty escrow hold. A release to the seller moves nothing —
        // the seller already has the money, so there is no transaction to stage.
        Result<DisputeExecutionLegs> staged;
        if (postRelease && resolution == DisputeResolution.ReleaseSeller)
        {
            staged = new DisputeExecutionLegs(0m, 0m);
        }
        else if (postRelease)
        {
            staged = await ledger.StagePostReleaseDisputeExecutionAsync(
                deal, hold, resolution, sellerShare, sellerWallet, buyerWallet, createdBy, ct);
        }
        else
        {
            staged = await ledger.StageDisputeExecutionAsync(
                deal, hold, resolution, sellerShare, sellerWallet, buyerWallet, reason, createdBy, ct);
        }
        if (staged.IsFailure) return staged.Error;

        var moved = resolution == DisputeResolution.RefundBuyer
            ? deal.ResolveDisputeRefund(now)
            : deal.ResolveDisputeRelease(now);
        if (moved.IsFailure) return moved.Error;

        // A release to the seller is a successful deal for the seller — the same rule
        // as the normal release path (buyer confirmation and automatic release).
        // Not for a post-release dispute: the release already counted the deal once.
        if (!postRelease && sellerShare > 0)
        {
            var store = await db.StoreProfiles.FirstOrDefaultAsync(s => s.UserId == deal.SellerId, ct);
            if (store is null)
            {
                var seller = await db.Users.FirstOrDefaultAsync(u => u.Id == deal.SellerId, ct);
                store = new StoreProfile { UserId = deal.SellerId, StoreName = seller?.Name ?? string.Empty };
                db.StoreProfiles.Add(store);
            }
            store.SuccessfulDeals += 1;
        }

        dispute.Status = finalStatus;
        dispute.Resolution = resolution;
        dispute.ResolvedAt = now;
        // ResolvedByAdminId stays null here: the caller sets it when an admin
        // executed/decided (it points at Cycle 9 AdminUsers, not app users).

        await CloseDisputeTicketsAsync(deal, dispute, now, ct);

        return new DisputeExecutionDto(
            dispute.Id, dispute.Number, ApiNames.Of(resolution),
            staged.Value.SellerAmount, staged.Value.BuyerAmount, fee, ApiNames.Of(deal.Status));
    }

    /// <summary>
    /// The dispute's support ticket mirrors its lifecycle: it closes with the
    /// dispute. It is found by the dispute number in its subject; tickets the
    /// user opened himself about the same deal have their own subject and stay
    /// untouched. Stages only; the caller saves.
    /// </summary>
    public async Task CloseDisputeTicketsAsync(Deal deal, Dispute dispute, DateTime now, CancellationToken ct)
    {
        var tickets = await db.SupportTickets
            .Where(t => t.DealId == deal.Id && t.Status != TicketStatus.Closed && t.Subject.Contains(dispute.Number))
            .ToListAsync(ct);
        foreach (var ticket in tickets)
        {
            ticket.Status = TicketStatus.Closed;
            ticket.ClosedAt = now;
        }
    }

    /// <summary>
    /// The dispute ended without moving money (admin returned the deal to
    /// inspection, or the buyer closed it): the escrow hold frozen at opening
    /// goes back to Held so the normal release path can use it again. A hold
    /// that was already Released (post-completion dispute) is left alone.
    /// Stages only; the caller saves.
    /// </summary>
    public async Task UnfreezeHoldAsync(Deal deal, CancellationToken ct)
    {
        var hold = await db.EscrowHolds.FirstOrDefaultAsync(h => h.DealId == deal.Id, ct);
        if (hold is { Status: EscrowStatus.FrozenDispute })
            hold.Status = EscrowStatus.Held;
    }
}
