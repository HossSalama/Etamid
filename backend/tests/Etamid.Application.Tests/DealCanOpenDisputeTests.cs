using System.Text.Json;
using Etamid.Application.Deals;

namespace Etamid.Application.Tests;

public class DealCanOpenDisputeTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static DealSummaryDto Summary(params string[] actions) => new(
        Id: 1, Number: 45994, Title: "Used phone", Amount: 1000m, Currency: "SAR", Status: "inspection",
        Role: "buyer", CounterpartyName: "Mobile Shop", CounterpartyCode: "MBL5H0P1",
        CreatedAt: DateTime.UtcNow, AvailableActions: actions);

    private static DealDetailDto Detail(params string[] actions) => new(
        Id: 1, Number: 45994, Title: "Used phone", Description: "desc", Amount: 1000m, Currency: "SAR",
        Status: "inspection", Role: "buyer", CounterpartyName: "Mobile Shop", CounterpartyCode: "MBL5H0P1",
        CounterpartyAvatarUrl: null, CounterpartyWhatsapp: null!, PartyId: 2,
        DurationValue: 30, DurationUnit: "day", NeedShipping: false, ShippingCompanyId: null, ShippingAddressId: null,
        FeeAmount: null, SellerNetAmount: null, IsDisputed: false, IsRated: false,
        CreatedAt: DateTime.UtcNow, RespondDeadlineAt: DateTime.UtcNow, AcceptedAt: null, FundedAt: null,
        DeliveredAt: null, InspectionEndsAt: null, CompletedAt: null, ExpiresAt: null,
        ContractHash: null, PendingEdit: null, AvailableActions: actions, Timeline: []);

    [Fact]
    public void Flag_is_true_only_when_dispute_is_available()
    {
        Summary("release", "dispute").CanOpenDispute.Should().BeTrue();
        Summary("release").CanOpenDispute.Should().BeFalse();
        Summary().CanOpenDispute.Should().BeFalse();

        Detail("dispute").CanOpenDispute.Should().BeTrue();
        Detail("rate").CanOpenDispute.Should().BeFalse();
    }

    [Fact]
    public void Flag_serializes_as_canOpenDispute()
    {
        JsonSerializer.Serialize(Summary("dispute"), Web).Should().Contain("\"canOpenDispute\":true");
        JsonSerializer.Serialize(Summary("release"), Web).Should().Contain("\"canOpenDispute\":false");
    }
}
