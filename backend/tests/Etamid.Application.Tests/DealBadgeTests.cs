using Etamid.Application.Deals.Services;
using Etamid.Domain.Deals;

namespace Etamid.Application.Tests;

public class DealBadgeTests
{
    private static readonly DateTime Now = new(2026, 11, 11, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void More_than_three_days_is_green_with_whole_days()
    {
        var badge = DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromDays(5), null, Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("5 days left");
        badge.Color.Should().Be("green");
        badge.RemainingSeconds.Should().Be(5 * 24 * 3600);
    }

    [Fact]
    public void Exactly_three_days_is_yellow_like_the_iOS_example()
    {
        var badge = DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromDays(3), null, Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("3 days left");
        badge.Color.Should().Be("yellow");
        badge.RemainingSeconds.Should().Be(259200);
    }

    [Fact]
    public void Six_hours_is_red()
    {
        var badge = DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromHours(6), null, Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("6 hours left");
        badge.Color.Should().Be("red");
        badge.RemainingSeconds.Should().Be(6 * 3600);
    }

    [Fact]
    public void Under_an_hour_shows_minutes_rounded_up()
    {
        // 30m30s left: ceiling, so the badge never says "0 minutes left" while
        // seconds still remain.
        var badge = DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromMinutes(30).Add(TimeSpan.FromSeconds(30)), null, Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("31 minutes left");
        badge.Color.Should().Be("red");
        badge.RemainingSeconds.Should().Be(1830);
    }

    [Fact]
    public void Singular_units_use_singular_words()
    {
        DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromDays(1).Add(TimeSpan.FromHours(2)), null, Now)!
            .Text.Should().Be("1 day left");
        DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromHours(1), null, Now)!
            .Text.Should().Be("1 hour left");
        DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromSeconds(30), null, Now)!
            .Text.Should().Be("1 minute left");
    }

    [Fact]
    public void Past_inspection_end_is_grey_expired_with_zero_seconds()
    {
        var badge = DealBadge.For(DealStatus.Inspection, TimeSpan.FromDays(1), Now.AddHours(-1), Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("Expired");
        badge.Color.Should().Be("grey");
        badge.RemainingSeconds.Should().Be(0);
    }

    [Theory]
    [InlineData(DealStatus.Disputed)]
    [InlineData(DealStatus.RefundPending)]
    [InlineData(DealStatus.Released)]
    [InlineData(DealStatus.Rejected)]
    [InlineData(DealStatus.Cancelled)]
    [InlineData(DealStatus.Expired)]
    [InlineData(DealStatus.Refunded)]
    public void Statuses_without_an_active_deadline_have_no_badge(DealStatus status)
    {
        DealBadge.For(status, TimeSpan.FromDays(2), Now.AddDays(2), Now)
            .Should().BeNull();
    }

    [Theory]
    [InlineData(DealStatus.Funded)]
    [InlineData(DealStatus.InDelivery)]
    public void Funded_and_in_delivery_show_the_full_duration(DealStatus status)
    {
        // The deal is executing: the badge shows the entered duration, like
        // pending and awaiting-funding do — a 7-day deal reads "7 days left".
        var badge = DealBadge.For(status, TimeSpan.FromDays(7), null, Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("7 days left");
        badge.Color.Should().Be("green");
        badge.RemainingSeconds.Should().Be(7 * 24 * 3600);
    }

    [Fact]
    public void PendingAcceptance_shows_the_full_duration()
    {
        // The duration is shown as entered, whatever the inspection end says:
        // a 2-day deal reads "2 days left" even though inspection would end in 10.
        var badge = DealBadge.For(DealStatus.PendingAcceptance, TimeSpan.FromDays(2), Now.AddDays(10), Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("2 days left");
        badge.Color.Should().Be("yellow");
    }

    [Fact]
    public void AwaitingFunding_shows_the_full_duration()
    {
        var badge = DealBadge.For(DealStatus.AwaitingFunding, TimeSpan.FromDays(5), null, Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("5 days left");
        badge.Color.Should().Be("green");
    }

    [Fact]
    public void Inspection_counts_the_inspection_end_live()
    {
        var badge = DealBadge.For(DealStatus.Inspection, TimeSpan.FromDays(9), Now.AddHours(2), Now);

        badge.Should().NotBeNull();
        badge!.Text.Should().Be("2 hours left");
        badge.Color.Should().Be("red");
    }

    [Fact]
    public void Missing_inspection_end_has_no_badge()
    {
        DealBadge.For(DealStatus.Inspection, TimeSpan.FromDays(1), null, Now).Should().BeNull();
    }

    [Fact]
    public void Disputed_deal_has_no_badge_even_though_it_still_reads_inspection()
    {
        // A dispute no longer moves the deal out of Inspection, but its clock is
        // frozen (auto-release is blocked), so a live countdown would mislead.
        DealBadge.For(DealStatus.Inspection, TimeSpan.FromDays(9), Now.AddHours(2), Now, isDisputed: true)
            .Should().BeNull();

        // The same deal undisputed still counts down.
        DealBadge.For(DealStatus.Inspection, TimeSpan.FromDays(9), Now.AddHours(2), Now, isDisputed: false)
            .Should().NotBeNull();
    }
}
