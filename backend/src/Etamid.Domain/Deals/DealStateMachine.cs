namespace Etamid.Domain.Deals;

/// <summary>
/// The only legal moves between deal states. The deal status is deliberately separate from the
/// payment status (<c>PaymentStatus</c>): a payment can succeed while the deal is already expired.
/// </summary>
public static class DealStateMachine
{
    private static readonly Dictionary<DealStatus, DealStatus[]> Transitions = new()
    {
        [DealStatus.PendingAcceptance] = [DealStatus.AwaitingFunding, DealStatus.Rejected, DealStatus.Cancelled, DealStatus.Expired],
        [DealStatus.AwaitingFunding] = [DealStatus.Inspection, DealStatus.Cancelled, DealStatus.Expired],
        // Funded and InDelivery are dead since the deliver step was removed
        // (Dec 2026): funding moves a deal straight to Inspection. The values
        // stay in the enum only so old rows and history still read.
        [DealStatus.Funded] = [],
        [DealStatus.InDelivery] = [],
        [DealStatus.Inspection] = [DealStatus.Released, DealStatus.Disputed, DealStatus.RefundPending],
        [DealStatus.Disputed] = [DealStatus.Released, DealStatus.RefundPending, DealStatus.Inspection],
        [DealStatus.RefundPending] = [DealStatus.Refunded],
        // Released is terminal EXCEPT for dispute resolution: a dispute no longer
        // moves the deal anywhere (Dec 2026 — the deal stays in its tab while a
        // dispute is open), but resolving one may still refund it, moving it to
        // RefundPending. The Disputed entries stay so old rows still resolve.
        [DealStatus.Released] = [DealStatus.Disputed, DealStatus.RefundPending],
        [DealStatus.Rejected] = [],
        [DealStatus.Cancelled] = [],
        [DealStatus.Expired] = [],
        [DealStatus.Refunded] = []
    };

    public static bool CanMove(DealStatus from, DealStatus to)
        => Transitions.TryGetValue(from, out var allowed) && allowed.Contains(to);

    public static bool IsTerminal(DealStatus status)
        => Transitions.TryGetValue(status, out var allowed) && allowed.Length == 0;

    /// <summary>Statuses while money sits in escrow (or may still be claimed from it).</summary>
    public static bool HoldsMoney(DealStatus status)
        => status is DealStatus.Funded or DealStatus.InDelivery or DealStatus.Inspection
            or DealStatus.Disputed or DealStatus.RefundPending;
}
