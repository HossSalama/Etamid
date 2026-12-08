using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Etamid.Infrastructure.Payments;

namespace Etamid.Api.IntegrationTests;

/// <summary>
/// Shipping, seller-first (no tracking in v1):
/// - only the seller creates the deal and picks the carrier;
/// - accepting takes an optional body — only the payment method the buyer
///   picked (apple_pay / mada / wallet / card); no delivery address: the
///   address used to be supplied at accept and frozen into the deal, but
///   shipping is moving to the shipping carrier APIs, so the address is
///   collected there instead;
/// - there is no deliver step: funding starts inspection at once, the
///   tracking endpoint is gone, and the deal ends with the buyer's receipt
///   confirmation.
/// </summary>
public class DealShippingTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private static int _counter = 5000;

    private readonly HttpClient _anon = factory.CreateClient();

    private sealed record Party(HttpClient Client, string Phone);

    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string> ErrorCode(HttpResponseMessage r)
        => (await Json(r)).GetProperty("errors")[0].GetProperty("code").GetString()!;

    private async Task<Party> NewUser()
    {
        var n = Interlocked.Increment(ref _counter);
        var local = $"05055{n:D5}";
        var email = $"ship.{n}@example.com";

        var registration = await _anon.PostAsJsonAsync("/api/v1/auth/register/individual",
            new { username = "Ship User " + n, phone = local, email, password = Password, acceptTerms = true });
        registration.StatusCode.Should().Be(HttpStatusCode.Created, await registration.Content.ReadAsStringAsync());
        var code = factory.Emails.CodeFor(email);
        var verify = await _anon.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone = local, code });
        verify.StatusCode.Should().Be(HttpStatusCode.OK, await verify.Content.ReadAsStringAsync());
        var token = (await Json(verify)).GetProperty("data").GetProperty("accessToken").GetString()!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Party(client, local);
    }

    private static async Task<HttpResponseMessage> Post(HttpClient c, string url, object? body = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body ?? new { }) };
        if (key is not null) request.Headers.Add("X-Idempotency-Key", key);
        return await c.SendAsync(request);
    }

    private static string Key() => Guid.NewGuid().ToString("N");

    private static async Task<long> ShippingCompanyId(Party buyer)
    {
        var lookup = await Json(await buyer.Client.GetAsync("/api/v1/lookups/shipping-companies"));
        var companies = lookup.GetProperty("data");
        companies.GetArrayLength().Should().BeGreaterThan(0);
        return companies[0].GetProperty("id").GetInt64();
    }

    private static async Task<long> CreateShippingDeal(Party seller, Party buyer, long companyId)
    {
        var r = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Shipped item", buyerPhoneOrCode = buyer.Phone, description = "Delivery to buyer address",
            amount = 250m, durationValue = 3, durationUnit = "day", needShipping = true,
            shippingCompanyId = companyId
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();
    }

    private static async Task AcceptDeal(Party buyer, long dealId)
    {
        var r = await Post(buyer.Client, $"/api/v1/deals/{dealId}/accept");
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
    }

    private async Task<long> FundedShippingDeal(Party buyer, Party seller, long companyId)
    {
        var id = await CreateShippingDeal(seller, buyer, companyId);
        await AcceptDeal(buyer, id);
        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var providerPaymentId = (await Json(fund)).GetProperty("data").GetProperty("providerPaymentId").GetString()!;
        var body = JsonSerializer.Serialize(new { eventId = "evt_" + Key(), type = "payment.succeeded", providerPaymentId, amount = 250m, currency = "SAR" });
        var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        webhook.Headers.Add("X-Signature", HmacWebhookSignatureVerifier.Sign(EtamidFactory.WebhookSecret, body));
        (await _anon.SendAsync(webhook)).StatusCode.Should().Be(HttpStatusCode.OK);
        return id;
    }

    private static async Task<JsonElement> DealDetail(Party viewer, long id)
    {
        var r = await viewer.Client.GetAsync($"/api/v1/deals/{id}");
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data");
    }

    [Fact]
    public async Task Accepting_a_shipping_deal_leaves_no_delivery_address()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);

        var id = await CreateShippingDeal(seller, buyer, companyId);

        // No address on the deal before the buyer accepts.
        (await DealDetail(buyer, id)).GetProperty("shippingAddressId").ValueKind.Should().Be(JsonValueKind.Null);

        await AcceptDeal(buyer, id);

        // Accept takes no delivery address anymore (shipping moves to the
        // shipping carrier APIs): the deal is accepted with no address set.
        var accepted = await DealDetail(buyer, id);
        accepted.GetProperty("status").GetString().Should().Be("awaiting_funding");
        accepted.GetProperty("shippingAddressId").ValueKind.Should().Be(JsonValueKind.Null);
        accepted.GetProperty("shippingAddressText").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Accepting_a_shipping_deal_without_an_address_succeeds()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);

        // Accept takes no body at all now — no terms flag, no address.
        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept");
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("awaiting_funding");
    }

    [Fact]
    public async Task Tracking_endpoint_is_gone_and_funding_starts_inspection()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await FundedShippingDeal(buyer, seller, companyId);

        // Funding already put the deal in inspection: no deliver step anymore,
        // so deliveredAt stays null.
        var detail = await DealDetail(buyer, id);
        detail.GetProperty("status").GetString().Should().Be("inspection");
        detail.GetProperty("deliveredAt").ValueKind.Should().Be(JsonValueKind.Null);

        // The tracking route no longer exists.
        var tracking = await buyer.Client.GetAsync($"/api/v1/deals/{id}/tracking");
        tracking.StatusCode.Should().Be(HttpStatusCode.OK, await tracking.Content.ReadAsStringAsync());
        (await ErrorCode(tracking)).Should().Be("NOT_FOUND");
    }

    [Fact]
    public async Task Funding_a_deal_without_shipping_starts_inspection()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var r = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Pickup item", buyerPhoneOrCode = buyer.Phone, description = "No shipping",
            amount = 100m, durationValue = 1, durationUnit = "day", needShipping = false
        });
        var id = (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();
        (await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var providerPaymentId = (await Json(fund)).GetProperty("data").GetProperty("providerPaymentId").GetString()!;
        var body = JsonSerializer.Serialize(new { eventId = "evt_" + Key(), type = "payment.succeeded", providerPaymentId, amount = 100m, currency = "SAR" });
        var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        webhook.Headers.Add("X-Signature", HmacWebhookSignatureVerifier.Sign(EtamidFactory.WebhookSecret, body));
        (await _anon.SendAsync(webhook)).StatusCode.Should().Be(HttpStatusCode.OK);

        // No deliver step: funding already put the deal in inspection.
        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("inspection");
    }

    [Fact]
    public async Task Accept_with_payment_method_shows_it_on_detail_list_and_home()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Shipped item", buyerPhoneOrCode = buyer.Phone, description = "Delivery to buyer address",
            amount = 250m, durationValue = 3, durationUnit = "day", needShipping = true,
            shippingCompanyId = companyId, dealDetails = "Buy a used phone, original, never opened."
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var id = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { paymentMethod = "apple_pay" });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());

        // Detail: everything the app's deal screen shows.
        var detail = await DealDetail(buyer, id);
        detail.GetProperty("paymentMethod").GetString().Should().Be("apple_pay");
        detail.GetProperty("shippingCompanyName").GetString().Should().BeOneOf("أرامكس", "Aramex");
        detail.GetProperty("dealDetails").GetString().Should().Be("Buy a used phone, original, never opened.");
        detail.GetProperty("durationValue").GetInt32().Should().Be(3);
        detail.GetProperty("durationUnit").GetString().Should().Be("day");
        detail.GetProperty("counterpartyWhatsapp").GetString().Should().EndWith(seller.Phone[1..]);
        detail.GetProperty("counterpartyAvatarUrl").ValueKind.Should().Be(JsonValueKind.Null);

        // List item (My Deals) carries the same fields, no second call needed.
        var list = await Json(await buyer.Client.GetAsync("/api/v1/deals?role=buyer&tab=new"));
        var item = list.GetProperty("data")[0];
        item.GetProperty("paymentMethod").GetString().Should().Be("apple_pay");
        item.GetProperty("shippingCompanyName").GetString().Should().BeOneOf("أرامكس", "Aramex");
        item.GetProperty("dealDetails").GetString().Should().Be("Buy a used phone, original, never opened.");
        item.GetProperty("durationValue").GetInt32().Should().Be(3);
        item.GetProperty("durationUnit").GetString().Should().Be("day");
        item.GetProperty("counterpartyWhatsapp").GetString().Should().EndWith(seller.Phone[1..]);
        item.GetProperty("counterpartyAvatarUrl").ValueKind.Should().Be(JsonValueKind.Null);

        // Home active deals too (awaiting_funding is active under both rules).
        var home = await Json(await buyer.Client.GetAsync("/api/v1/home"));
        var active = home.GetProperty("data").GetProperty("activeDeals")[0];
        active.GetProperty("paymentMethod").GetString().Should().Be("apple_pay");
        active.GetProperty("dealDetails").GetString().Should().Be("Buy a used phone, original, never opened.");
        active.GetProperty("counterpartyWhatsapp").GetString().Should().EndWith(seller.Phone[1..]);
    }

    [Fact]
    public async Task Accept_with_unknown_payment_method_is_rejected()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { paymentMethod = "cash" });
        accept.StatusCode.Should().Be(HttpStatusCode.OK);
        (await ErrorCode(accept)).Should().Be("INVALID_VALUE");

        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("pending_acceptance");
    }
}
