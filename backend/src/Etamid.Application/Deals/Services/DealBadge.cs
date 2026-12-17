using Etamid.Application.Common;
using Etamid.Domain.Deals;

namespace Etamid.Application.Deals.Services;

/// <summary>
/// The time-left badge shown on a deal (the iOS example: "3 days left").
/// JSON names are text / color / remainingSeconds, as in the OpenAPI Badge schema.
/// </summary>
public sealed record DealBadgeDto(string Text, string Color, int RemainingSeconds);

/// <summary>
/// Computes the badge from the execution duration the seller entered, not
/// from a step deadline: while the deal is waiting (accepting, funding) the
/// badge shows the full duration — a 30-day deal reads "30 days left"
/// however long it has been waiting. During inspection the duration runs
/// down from funding, so the badge counts InspectionEndsAt live. Every
/// other status has no running clock, so no badge (refund-pending is
/// frozen; released and beyond are done). The Funded / InDelivery branches
/// below are kept for old rows only: since the deliver step was removed
/// (Dec 2026) funding moves a deal straight to Inspection. A disputed deal
/// keeps its badge: the dispute stays in place (the deal still reads
/// Inspection) and the countdown keeps showing the inspection deadline
/// even though auto-release is blocked while the dispute is open.
/// </summary>
public static class DealBadge
{
    private static readonly TimeSpan YellowWithin = TimeSpan.FromDays(3);
    private static readonly TimeSpan RedWithin = TimeSpan.FromHours(6);

    public static DealBadgeDto? For(
        DealStatus status, TimeSpan duration, DateTime? inspectionEndsAt, DateTime now)
    {
        TimeSpan? remaining = status switch
        {
            DealStatus.PendingAcceptance => duration,
            DealStatus.AwaitingFunding => duration,
            DealStatus.Funded => duration,
            DealStatus.InDelivery => duration,
            DealStatus.Inspection => inspectionEndsAt is { } ends ? ends - now : null,
            _ => null
        };
        if (remaining is null) return null;

        // The clock ran out but the status still has an active deadline (e.g. the
        // maintenance worker has not expired it yet): show a spent badge, not a
        // negative countdown.
        if (remaining.Value <= TimeSpan.Zero)
            return new DealBadgeDto(LanguageHelper.Pick("منتهي", "Expired"), "grey", 0);
        var left = remaining.Value;

        // Ceiling, so the count never shows a smaller unit than the time left.
        var remainingSeconds = (int)Math.Ceiling(left.TotalSeconds);
        var color = left > YellowWithin ? "green" : left > RedWithin ? "yellow" : "red";

        // Text: whole days while a day or more is left, whole hours below a day,
        // whole minutes below an hour. Hours/minutes use ceiling so the badge never
        // says "0 minutes left" (or "0 hours left") while seconds still remain.
        // Singular units use the singular word ("1 day left", not "1 days left").
        // Localized by the request's Accept-Language (LanguageHelper), like
        // every other display string: Arabic requests get Arabic badge text.
        string text;
        if (left >= TimeSpan.FromDays(1))
        {
            var days = (int)Math.Floor(left.TotalDays);
            text = LanguageHelper.Pick(
                days == 1 ? "متبقي يوم" : days == 2 ? "متبقي يومان" : $"متبقي {days} أيام",
                days == 1 ? "1 day left" : $"{days} days left");
        }
        else if (left >= TimeSpan.FromHours(1))
        {
            var hours = (int)Math.Ceiling(left.TotalHours);
            text = LanguageHelper.Pick(
                hours == 1 ? "متبقي ساعة" : hours == 2 ? "متبقي ساعتان" : $"متبقي {hours} ساعات",
                hours == 1 ? "1 hour left" : $"{hours} hours left");
        }
        else
        {
            var minutes = (int)Math.Ceiling(left.TotalMinutes);
            text = LanguageHelper.Pick(
                minutes == 1 ? "متبقي دقيقة" : minutes == 2 ? "متبقي دقيقتان" : $"متبقي {minutes} دقائق",
                minutes == 1 ? "1 minute left" : $"{minutes} minutes left");
        }

        return new DealBadgeDto(text, color, remainingSeconds);
    }
}
