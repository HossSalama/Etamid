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
/// - accepting takes an optional body — the payment method the buyer picked
///   (apple_pay / mada / wallet / card) plus the delivery address the buyer
///   picked on the accept page; the address is required when the deal needs
///   shipping and is frozen into the deal before the contract is sealed;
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

    private static async Task<long> AddAddress(Party who, string label, string city, decimal? latitude = null, decimal? longitude = null)
    {
        var r = await who.Client.PostAsJsonAsync("/api/v1/me/addresses", new
        {
            label,
            recipientName = "Default Address User",
            recipientPhone = who.Phone,
            city,
            district = "Al Olaya",
            street = "King Fahd Road",
            buildingNo = "12",
            postalCode = "12213",
            latitude,
            longitude,
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();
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

    private async Task<long> FundedShippingDeal(Party buyer, Party seller, long companyId)
    {
        var id = await CreateShippingDeal(seller, buyer, companyId);
        var addressId = await AddAddress(buyer, "البيت", "Riyadh");
        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { shippingAddressId = addressId });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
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

    // A released deal leaves the seller with 950 SAR (1000 - 50 fee) in the
    // wallet — the only way to give a buyer a spendable balance without
    // driving a whole dispute through the API.
    private async Task<long> ReleasedDeal(Party buyer, Party seller)
    {
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = buyer.Phone, description = "iPhone in good condition",
            amount = 1000m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var id = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        (await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var providerPaymentId = (await Json(fund)).GetProperty("data").GetProperty("providerPaymentId").GetString()!;
        var body = JsonSerializer.Serialize(new { eventId = "evt_" + Key(), type = "payment.succeeded", providerPaymentId, amount = 1000m, currency = "SAR" });
        var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        webhook.Headers.Add("X-Signature", HmacWebhookSignatureVerifier.Sign(EtamidFactory.WebhookSecret, body));
        (await _anon.SendAsync(webhook)).StatusCode.Should().Be(HttpStatusCode.OK);
        var release = await Post(buyer.Client, $"/api/v1/deals/{id}/release", null, Key());
        release.StatusCode.Should().Be(HttpStatusCode.OK, await release.Content.ReadAsStringAsync());
        return id;
    }

    private static async Task<JsonElement> DealDetail(Party viewer, long id)
    {
        var r = await viewer.Client.GetAsync($"/api/v1/deals/{id}");
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data");
    }

    [Fact]
    public async Task Accepting_a_shipping_deal_without_an_address_is_rejected()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);

        var id = await CreateShippingDeal(seller, buyer, companyId);

        // No address on the deal before the buyer accepts.
        (await DealDetail(buyer, id)).GetProperty("shippingAddressId").ValueKind.Should().Be(JsonValueKind.Null);

        // A shipping deal cannot be accepted without the delivery address:
        // the buyer picks it on the accept page (address + payment + accept
        // in one tap). The buyer here has no address at all, so there is no
        // default to fall back to and the call is rejected until one is supplied.
        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept");
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        (await ErrorCode(accept)).Should().Be("INVALID_VALUE");

        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("pending_acceptance");
    }

    [Fact]
    public async Task Accepting_a_shipping_deal_with_an_address_stores_it()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        var addressId = await AddAddress(buyer, "البيت", "Riyadh");

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { shippingAddressId = addressId });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());

        var accepted = await DealDetail(buyer, id);
        accepted.GetProperty("status").GetString().Should().Be("awaiting_funding");
        accepted.GetProperty("shippingAddressId").GetInt64().Should().Be(addressId);
        accepted.GetProperty("shippingAddressText").GetString().Should().Contain("Riyadh");
    }

    [Fact]
    public async Task Funding_from_wallet_with_an_address_accepts_and_stores_it()
    {
        // The buyer already has 950 SAR from a released deal (same pattern
        // as the wallet tests): no separate accept call — funding itself
        // accepts the pending deal and stores the picked address.
        var buyer = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, buyer);
        (await Post(buyer.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        var addressId = await AddAddress(buyer, "البيت", "Riyadh");

        var before = await Json(await buyer.Client.GetAsync("/api/v1/me/wallet"));
        before.GetProperty("data").GetProperty("availableBalance").GetDecimal().Should().Be(950m);

        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund-from-wallet", new { shippingAddressId = addressId });
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var done = (await Json(fund)).GetProperty("data");
        done.GetProperty("status").GetString().Should().Be("inspection");
        done.GetProperty("shippingAddressId").GetInt64().Should().Be(addressId);
        done.GetProperty("shippingAddressText").GetString().Should().Contain("Riyadh");
        done.GetProperty("shippingAddressText").GetString().Should().Contain("Default Address User");

        var after = await Json(await buyer.Client.GetAsync("/api/v1/me/wallet"));
        after.GetProperty("data").GetProperty("availableBalance").GetDecimal().Should().Be(700m);
        after.GetProperty("data").GetProperty("escrowHeld").GetDecimal().Should().Be(250m);
    }

    [Fact]
    public async Task Funding_from_wallet_freezes_the_shipping_coordinates()
    {
        // The deal detail (and home/list) returns the delivery address coordinates
        // the buyer picked at acceptance, so the app can pin it on the map.
        // Editing the saved address afterwards must not move the pin: the
        // coordinates freeze into the deal with the snapshot text.
        var buyer = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, buyer);
        (await Post(buyer.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        var addressId = await AddAddress(buyer, "البيت", "Riyadh", latitude: 24.7136m, longitude: 46.6753m);

        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund-from-wallet", new { shippingAddressId = addressId });
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var done = (await Json(fund)).GetProperty("data");
        done.GetProperty("status").GetString().Should().Be("inspection");
        done.GetProperty("shippingLatitude").GetDecimal().Should().Be(24.7136m);
        done.GetProperty("shippingLongitude").GetDecimal().Should().Be(46.6753m);

        // The detail carries the same frozen pair...
        var detail = await DealDetail(buyer, id);
        detail.GetProperty("shippingLatitude").GetDecimal().Should().Be(24.7136m);
        detail.GetProperty("shippingLongitude").GetDecimal().Should().Be(46.6753m);

        // ...even after the saved address moves to Jeddah.
        var moved = await buyer.Client.PutAsJsonAsync($"/api/v1/me/addresses/{addressId}", new
        {
            label = "البيت",
            recipientName = "Default Address User",
            recipientPhone = buyer.Phone,
            city = "Jeddah",
            district = "Al Olaya",
            street = "King Fahd Road",
            buildingNo = "12",
            postalCode = "12213",
            latitude = 21.4858m,
            longitude = 39.1925m
        });
        moved.StatusCode.Should().Be(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync());

        detail = await DealDetail(buyer, id);
        detail.GetProperty("shippingLatitude").GetDecimal().Should().Be(24.7136m);
        detail.GetProperty("shippingLongitude").GetDecimal().Should().Be(46.6753m);
        detail.GetProperty("shippingAddressText").GetString().Should().Contain("Riyadh");
    }

    [Fact]
    public async Task Funding_from_wallet_without_an_address_id_uses_the_default_address()
    {
        var buyer = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, buyer);
        (await Post(buyer.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        await AddAddress(buyer, "البيت", "Riyadh");
        var defaultId = await AddAddress(buyer, "الشغل", "Jeddah"); // the newest address is the default

        // No body at all: the saved default address is picked up and shown in the response.
        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund-from-wallet");
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var done = (await Json(fund)).GetProperty("data");
        done.GetProperty("status").GetString().Should().Be("inspection");
        done.GetProperty("shippingAddressId").GetInt64().Should().Be(defaultId);
        done.GetProperty("shippingAddressText").GetString().Should().Contain("Jeddah");
    }

    [Fact]
    public async Task Funding_from_wallet_without_any_saved_address_is_rejected()
    {
        var buyer = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, buyer);
        (await Post(buyer.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var id = await CreateShippingDeal(seller, buyer, await ShippingCompanyId(buyer));

        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund-from-wallet");
        (await ErrorCode(fund)).Should().Be("INVALID_VALUE");
        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("pending_acceptance");
    }

    [Fact]
    public async Task Accepting_without_an_address_uses_the_default_address()
    {
        // Same shared helper as funding: no address sent on accept, the
        // buyer's default address (the first one saved is the default)
        // flows into the deal on its own.
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        var addressId = await AddAddress(buyer, "البيت", "Riyadh");

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept");
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());

        var accepted = await DealDetail(buyer, id);
        accepted.GetProperty("status").GetString().Should().Be("awaiting_funding");
        accepted.GetProperty("shippingAddressId").GetInt64().Should().Be(addressId);
        accepted.GetProperty("shippingAddressText").GetString().Should().Contain("Riyadh");
    }

    [Fact]
    public async Task An_explicitly_picked_address_wins_over_the_default()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        await AddAddress(buyer, "البيت", "Riyadh");
        var otherId = await AddAddress(buyer, "الشغل", "Jeddah");

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { shippingAddressId = otherId });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());

        var accepted = await DealDetail(buyer, id);
        accepted.GetProperty("shippingAddressId").GetInt64().Should().Be(otherId);
        accepted.GetProperty("shippingAddressText").GetString().Should().Contain("Jeddah");
    }

    [Fact]
    public async Task Accepting_with_someone_elses_address_is_rejected()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var companyId = await ShippingCompanyId(buyer);
        var id = await CreateShippingDeal(seller, buyer, companyId);
        var sellersAddressId = await AddAddress(seller, "البيت", "Jeddah");

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { shippingAddressId = sellersAddressId });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        (await ErrorCode(accept)).Should().Be("INVALID_VALUE");

        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("pending_acceptance");
    }

    [Fact]
    public async Task Accepting_a_deal_without_shipping_needs_no_address()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var r = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Pickup item", buyerPhoneOrCode = buyer.Phone, description = "No shipping",
            amount = 100m, durationValue = 1, durationUnit = "day", needShipping = false
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        var id = (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept");
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        (await DealDetail(buyer, id)).GetProperty("status").GetString().Should().Be("awaiting_funding");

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

        // Funding already put the deal in inspection, with no address on it.
        var detail = await DealDetail(buyer, id);
        detail.GetProperty("status").GetString().Should().Be("inspection");
        detail.GetProperty("shippingAddressText").ValueKind.Should().Be(JsonValueKind.Null);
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
        var addressId = await AddAddress(buyer, "البيت", "Riyadh");

        var accept = await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { paymentMethod = "apple_pay", shippingAddressId = addressId });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());

        // Detail: everything the app's deal screen shows.
        var detail = await DealDetail(buyer, id);
        detail.GetProperty("paymentMethod").GetString().Should().Be("apple_pay");
        detail.GetProperty("shippingAddressId").GetInt64().Should().Be(addressId);
        detail.GetProperty("shippingAddressText").GetString().Should().Contain("Riyadh");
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
