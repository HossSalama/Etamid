using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Disputes;
using Etamid.Domain.Support;
using Etamid.Infrastructure.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Etamid.Api.IntegrationTests;

/// <summary>
/// Admin dispute decision + buyer close (Shahd, 13 Dec 2026): the admin decides
/// "refunded" (full amount back to the buyer's wallet) or "inspection" (the deal
/// continues as it was, no money moves, the original inspection deadline stands);
/// if the parties agree between themselves the buyer closes the dispute. The
/// support ticket auto-opened with the dispute auto-closes in every case.
/// Exactly one dispute per deal, ever: no second dispute after a decision or
/// a buyer close, even inside the window.
/// </summary>
public class DisputeDecisionTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private const long DisputeReason = 7;
    private static int _counter = 900;

    private readonly HttpClient _anon = factory.CreateClient();

    private sealed record Party(HttpClient Client, string Phone);

    // ------------------------------------------------------------------ helpers
    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<JsonElement> Data(HttpResponseMessage r) => (await Json(r)).GetProperty("data");

    private static string ErrorCode(JsonElement root)
        => root.GetProperty("errors")[0].GetProperty("code").GetString()!;

    private async Task<Party> NewUser()
    {
        var n = Interlocked.Increment(ref _counter);
        var local = $"05098{n:D5}";
        var email = $"decision.{n}@example.com";

        var registration = await _anon.PostAsJsonAsync("/api/v1/auth/register/individual",
            new { username = "Decision User " + n, phone = local, email, password = Password, acceptTerms = true });
        registration.StatusCode.Should().Be(HttpStatusCode.Created, await registration.Content.ReadAsStringAsync());
        var code = factory.Emails.CodeFor(email);
        var verify = await _anon.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone = local, code });
        verify.StatusCode.Should().Be(HttpStatusCode.OK, await verify.Content.ReadAsStringAsync());
        var token = (await Json(verify)).GetProperty("data").GetProperty("accessToken").GetString()!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Party(client, local);
    }

    private Task<AdminClient> AdminOperator()
        => AdminTestKit.CreateAsync(factory, "admin.disputes.view", "admin.disputes.decide");

    private static async Task<HttpResponseMessage> Post(HttpClient c, string url, object? body = null, string? key = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body ?? new { }) };
        if (key is not null) request.Headers.Add("X-Idempotency-Key", key);
        return await c.SendAsync(request);
    }

    private static string Key() => Guid.NewGuid().ToString("N");

    private static async Task<long> CreateDeal(Party buyer, Party seller, decimal amount = 1000m, int hours = 24)
    {
        var r = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = buyer.Phone, description = "iPhone in good condition",
            amount, durationValue = hours, durationUnit = "hour", needShipping = false
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();
    }

    private async Task<long> InspectionDeal(Party buyer, Party seller, decimal amount = 1000m)
    {
        var id = await CreateDeal(buyer, seller, amount);
        (await Post(buyer.Client, $"/api/v1/deals/{id}/accept", new { acceptTerms = true }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(buyer.Client, $"/api/v1/deals/{id}/fund", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var providerPaymentId = (await Json(fund)).GetProperty("data").GetProperty("providerPaymentId").GetString()!;
        var body = JsonSerializer.Serialize(new
        {
            eventId = "evt_" + Key(), type = "payment.succeeded", providerPaymentId, amount, currency = "SAR"
        });
        var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        webhook.Headers.Add("X-Signature", HmacWebhookSignatureVerifier.Sign(EtamidFactory.WebhookSecret, body));
        (await _anon.SendAsync(webhook)).StatusCode.Should().Be(HttpStatusCode.OK);
        return id;
    }

    private async Task<long> ReleasedDeal(Party buyer, Party seller, decimal amount = 1000m)
    {
        var id = await InspectionDeal(buyer, seller, amount);
        (await Post(buyer.Client, $"/api/v1/deals/{id}/release", null, Key()))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        return id;
    }

    private async Task<T> Db<T>(Func<IApplicationDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<IApplicationDbContext>());
    }

    private Task<long> UserIdOf(string phone) => Db(db =>
        db.Users.AsNoTracking().Where(u => u.Phone == phone).Select(u => u.Id).FirstAsync());

    private Task<decimal?> WalletBalanceOf(long userId) => Db(db =>
        db.Wallets.AsNoTracking().Where(w => w.UserId == userId).Select(w => (decimal?)w.AvailableBalance).FirstOrDefaultAsync());

    private Task<int> DisputeTransactionCount(long dealId) => Db(db =>
        db.LedgerTransactions.AsNoTracking().CountAsync(t => t.DealId == dealId && t.IdempotencyKey == "escrow-dispute:" + dealId));

    private Task<int> OpenTicketCount(long dealId) => Db(db =>
        db.SupportTickets.AsNoTracking().CountAsync(t => t.DealId == dealId && t.Status != TicketStatus.Closed));

    private static async Task<string> DealStatusOf(Party who, long dealId)
        => (await Data(await who.Client.GetAsync($"/api/v1/deals/{dealId}"))).GetProperty("status").GetString()!;

    private static async Task<long> OpenDispute(Party buyer, long dealId)
    {
        var r = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "The item arrived damaged." });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();
    }

    private static Task<HttpResponseMessage> TryOpenDispute(Party buyer, long dealId)
        => Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "Trying to open a second dispute." });

    // ------------------------------------------------------------------ tests

    [Fact]
    public async Task Admin_decide_refunded_from_escrow_refunds_buyer_and_closes_ticket()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        var disputeId = await OpenDispute(buyer, dealId);
        (await OpenTicketCount(dealId)).Should().Be(1);

        var admin = await AdminOperator();
        var decided = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "refunded", note = "Damage confirmed from the photos." });
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        var detail = await Data(decided);
        detail.GetProperty("status").GetString().Should().Be("resolved_buyer");
        detail.GetProperty("statusText").GetString().Should().Be("Decided for the buyer");
        detail.GetProperty("resolution").GetString().Should().Be("refund_buyer");

        (await DealStatusOf(buyer, dealId)).Should().Be("refunded");
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(1000m);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(0m);
        (await DisputeTransactionCount(dealId)).Should().Be(1);
        (await OpenTicketCount(dealId)).Should().Be(0);

        // Deciding again is a clean conflict and moves no money twice.
        var again = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "inspection" });
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(again)).Should().Be("DISPUTE_ALREADY_RESOLVED");
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(1000m);
        (await DisputeTransactionCount(dealId)).Should().Be(1);
    }

    [Fact]
    public async Task Admin_decide_refunded_after_release_claws_back_from_seller_wallet()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);
        var disputeId = await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var decided = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "refunded" });
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        (await Data(decided)).GetProperty("status").GetString().Should().Be("resolved_buyer");

        // Buyer whole again (seller net + platform fee), seller back to zero.
        (await DealStatusOf(buyer, dealId)).Should().Be("refunded");
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(1000m);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(0m);
        (await OpenTicketCount(dealId)).Should().Be(0);
    }

    [Fact]
    public async Task Admin_decide_refunded_after_release_uncovered_waits_refund_pending_then_completes()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);

        // The seller spends most of the wallet on his own purchase, so the
        // clawback (950) can no longer be covered (balance 50).
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var otherSeller = await NewUser();
        var purchaseId = await CreateDeal(seller, otherSeller, 900m);
        (await Post(seller.Client, $"/api/v1/deals/{purchaseId}/accept", new { acceptTerms = true }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Post(seller.Client, $"/api/v1/deals/{purchaseId}/fund-from-wallet", null, Key()))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(50m);

        var disputeId = await OpenDispute(buyer, dealId);
        var admin = await AdminOperator();
        var decided = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "refunded" });
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        (await Data(decided)).GetProperty("status").GetString().Should().Be("resolved_buyer");

        // Decision stands, money not yet moved, ticket closed.
        (await DealStatusOf(buyer, dealId)).Should().Be("refund_pending");
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(0m);
        (await OpenTicketCount(dealId)).Should().Be(0);

        // Completing now still fails cleanly (uncovered) and changes nothing.
        using (var scope = factory.Services.CreateScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var early = await sender.Send(new CompletePendingRefundCommand(dealId));
            early.IsFailure.Should().BeTrue();
        }
        (await DealStatusOf(buyer, dealId)).Should().Be("refund_pending");

        // The seller earns again; the worker command completes the refund.
        var secondBuyer = await NewUser();
        await ReleasedDeal(secondBuyer, seller);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(1000m);
        using (var scope = factory.Services.CreateScope())
        {
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var completed = await sender.Send(new CompletePendingRefundCommand(dealId));
            completed.IsSuccess.Should().BeTrue();
        }
        (await DealStatusOf(buyer, dealId)).Should().Be("refunded");
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(1000m);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(50m);
    }

    [Fact]
    public async Task Admin_decide_inspection_continues_deal_and_release_works_again()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        var disputeId = await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var decided = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "inspection", note = "The item matches the description." });
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        var detail = await Data(decided);
        detail.GetProperty("status").GetString().Should().Be("resolved_seller");
        detail.GetProperty("statusText").GetString().Should().Be("Decided for the seller");

        // Deal continues in inspection, no money moved, ticket closed.
        (await DealStatusOf(buyer, dealId)).Should().Be("inspection");
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(0m);
        (await DisputeTransactionCount(dealId)).Should().Be(0);
        (await OpenTicketCount(dealId)).Should().Be(0);

        // Release is unfrozen again.
        (await Post(buyer.Client, $"/api/v1/deals/{dealId}/release", null, Key()))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await DealStatusOf(buyer, dealId)).Should().Be("released");
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);

        // Exactly one dispute per deal: a second open inside the 3-day window
        // is rejected, and the detail no longer offers the dispute action.
        var second = await TryOpenDispute(buyer, dealId);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(second)).Should().Be("DEAL_DISPUTE_ALREADY_EXISTS");
        var deal = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}"));
        deal.GetProperty("hasDispute").GetBoolean().Should().BeTrue();
        deal.GetProperty("availableActions").EnumerateArray()
            .Select(a => a.GetString()).Should().NotContain("dispute");
    }

    [Fact]
    public async Task Buyer_closes_dispute_after_agreement_and_cannot_reopen()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        // The seller cannot close it; only the buyer can.
        var sellerTry = await Post(seller.Client, $"/api/v1/deals/{dealId}/dispute/close");
        sellerTry.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(sellerTry)).Should().Be("DEAL_ACTION_NOT_ALLOWED");

        var closed = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute/close");
        closed.StatusCode.Should().Be(HttpStatusCode.OK, await closed.Content.ReadAsStringAsync());
        var detail = await Data(closed);
        detail.GetProperty("status").GetString().Should().Be("closed");
        detail.GetProperty("availableActions").GetArrayLength().Should().Be(0);

        (await DealStatusOf(buyer, dealId)).Should().Be("inspection");
        (await OpenTicketCount(dealId)).Should().Be(0);

        // Closing again conflicts; a second dispute is rejected even inside
        // the window (exactly one dispute per deal, ever).
        var again = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute/close");
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(again)).Should().Be("DISPUTE_ALREADY_RESOLVED");

        var second = await TryOpenDispute(buyer, dealId);
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(second)).Should().Be("DEAL_DISPUTE_ALREADY_EXISTS");

        // Release then works normally.
        (await Post(buyer.Client, $"/api/v1/deals/{dealId}/release", null, Key()))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);
    }

    [Fact]
    public async Task Decide_rejects_unknown_decision_and_admin_without_permission()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        var disputeId = await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var bad = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "partial" });
        bad.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(bad)).Should().Be("INVALID_VALUE");

        var viewOnly = await AdminTestKit.CreateAsync(factory, "admin.disputes.view");
        var denied = await Post(viewOnly.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "refunded" });
        denied.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(denied)).Should().Be("ADMIN_FORBIDDEN");

        // Still open and decidable afterwards.
        var decided = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/decide",
            new { decision = "inspection" });
        decided.StatusCode.Should().Be(HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        (await Data(decided)).GetProperty("status").GetString().Should().Be("resolved_seller");
    }
}
