using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.Deals.Commands;
using Etamid.Infrastructure.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Etamid.Api.IntegrationTests;

/// <summary>
/// Disputes per the 16 Nov 2026 design decision: only the buyer opens a dispute
/// (with up to 5 attachments), the two parties never message each other — each
/// side talks to the admin only — the admin never decides a dispute, the admin
/// only executes what the buyer and the seller agreed, requests information
/// from the buyer, and sends the documents to the buyer for court when they
/// cannot agree. Money still moves through the escrow ledger when an agreement
/// is executed (full release / full refund / partial split).
/// Since Dec 2026 a dispute no longer moves the deal: an Inspection deal stays
/// Inspection, a Released deal stays Released, until the resolution moves it to
/// Released or Refunded — and opening one also opens a support ticket linked to
/// the deal, which closes when the dispute closes.
/// </summary>
public class DisputeTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private const long DisputeReason = 7;
    private static int _counter = 700;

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
        var local = $"05097{n:D5}";
        var email = $"dispute.{n}@example.com";

        var registration = await _anon.PostAsJsonAsync("/api/v1/auth/register/individual",
            new { username = "Dispute User " + n, phone = local, email, password = Password, acceptTerms = true });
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

    // Same as Post, but the request carries its own Accept-Language header,
    // so the test controls the response language per call (the pattern used
    // for rejectReason in DealsCycle3Tests).
    private static async Task<HttpResponseMessage> PostWithLanguage(HttpClient c, string url, object? body, string language)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body ?? new { }) };
        request.Headers.Add("Accept-Language", language);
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

    private static async Task Accept(Party buyer, long dealId)
        => (await Post(buyer.Client, $"/api/v1/deals/{dealId}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);

    private static async Task<string> StartFunding(Party buyer, long dealId, string? key = null)
    {
        var r = await Post(buyer.Client, $"/api/v1/deals/{dealId}/fund", null, key ?? Key());
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("providerPaymentId").GetString()!;
    }

    private async Task<HttpResponseMessage> SendWebhook(string eventId, string type, string providerPaymentId, decimal amount)
    {
        var body = JsonSerializer.Serialize(new { eventId, type, providerPaymentId, amount, currency = "SAR" });
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("X-Signature", HmacWebhookSignatureVerifier.Sign(EtamidFactory.WebhookSecret, body));
        return await _anon.SendAsync(request);
    }

    private async Task<long> FundedDeal(Party buyer, Party seller, decimal amount = 1000m, int hours = 24)
    {
        var id = await CreateDeal(buyer, seller, amount, hours);
        await Accept(buyer, id);
        var providerPaymentId = await StartFunding(buyer, id);
        (await SendWebhook("evt_" + Key(), "payment.succeeded", providerPaymentId, amount)).StatusCode.Should().Be(HttpStatusCode.OK);
        return id;
    }

    private async Task<long> InspectionDeal(Party buyer, Party seller, decimal amount = 1000m, int hours = 24)
        // Funding already puts the deal in inspection: no deliver step anymore.
        => await FundedDeal(buyer, seller, amount, hours);

    private async Task<long> ReleasedDeal(Party buyer, Party seller, decimal amount = 1000m, int hours = 24)
    {
        var id = await InspectionDeal(buyer, seller, amount, hours);
        var release = await Post(buyer.Client, $"/api/v1/deals/{id}/release", null, Key());
        release.StatusCode.Should().Be(HttpStatusCode.OK, await release.Content.ReadAsStringAsync());
        return id;
    }

    private async Task<T> Db<T>(Func<IApplicationDbContext, Task<T>> work)
    {
        using var scope = factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<IApplicationDbContext>());
    }

    private Task<long> UserIdOf(string phone) => Db(db =>
        db.Users.AsNoTracking().Where(u => u.Phone == phone).Select(u => u.Id).FirstAsync());

    private static async Task<long> OpenDispute(Party opener, long dealId, IReadOnlyList<string>? filePublicIds = null)
    {
        var r = await Post(opener.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "The item arrived damaged.", filePublicIds });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("id").GetInt64();
    }

    // A real 1x1 PNG, so the file sniffer detects an image (not just the extension).
    private static readonly byte[] PngBytes = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8Xw8AAwMCAO+ip1sAAAAASUVORK5CYII=");

    private static async Task<string> UploadDisputeFile(Party who)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(PngBytes), "file", "damage.png");
        content.Add(new StringContent("dispute"), "purpose");
        var r = await who.Client.PostAsync("/api/v1/uploads", content);
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("fileId").GetString()!;
    }

    // The admin uploads a dispute document (no app-user owner; purpose fixed to dispute).
    private static async Task<string> UploadAdminFile(AdminClient admin)
    {
        using var content = new MultipartFormDataContent();
        content.Add(new ByteArrayContent(PngBytes), "file", "court-documents.png");
        var r = await admin.Client.PostAsync("/api/v1/admin/uploads", content);
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("data").GetProperty("fileId").GetString()!;
    }

    private Task<decimal?> WalletBalanceOf(long userId) => Db(db =>
        db.Wallets.AsNoTracking().Where(w => w.UserId == userId).Select(w => (decimal?)w.AvailableBalance).FirstOrDefaultAsync());

    private Task<int> DisputeTransactionCount(long dealId) => Db(db =>
        db.LedgerTransactions.AsNoTracking().CountAsync(t => t.DealId == dealId && t.IdempotencyKey == "escrow-dispute:" + dealId));

    private Task<int> PostReleaseDisputeTransactionCount(long dealId) => Db(db =>
        db.LedgerTransactions.AsNoTracking().CountAsync(t => t.DealId == dealId && t.IdempotencyKey == "escrow-dispute-postrelease:" + dealId));

    private static async Task<IReadOnlyList<string>> AvailableActionsOf(Party who, long dealId)
        => (await Data(await who.Client.GetAsync($"/api/v1/deals/{dealId}")))
            .GetProperty("availableActions").EnumerateArray().Select(a => a.GetString()!).ToList();

    private static async Task<string> DealStatusOf(Party who, long dealId)
        => (await Data(await who.Client.GetAsync($"/api/v1/deals/{dealId}"))).GetProperty("status").GetString()!;

    private static async Task<long> DisputeIdOf(Party who, long dealId)
        => (await Data(await who.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"))).GetProperty("id").GetInt64();

    private static async Task<JsonElement> AdminDisputeDetail(AdminClient admin, long disputeId)
        => await Data(await admin.Client.GetAsync($"/api/v1/admin/disputes/{disputeId}"));

    // ------------------------------------------------------------------ tests

    [Fact]
    public async Task Seller_cannot_open_dispute_only_the_buyer_can()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);

        var sellerTry = await Post(seller.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "The seller cannot open a dispute." });
        sellerTry.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(sellerTry)).Should().Be("DEAL_ACTION_NOT_ALLOWED");

        // Nothing opened: the buyer still sees no dispute on the deal.
        var none = await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute");
        none.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(none)).Should().Be("DISPUTE_NOT_FOUND");

        var disputeId = await OpenDispute(buyer, dealId);

        var detail = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        detail.GetProperty("id").GetInt64().Should().Be(disputeId);
        detail.GetProperty("number").GetString().Should().Be($"DSP-{dealId:D6}");
        detail.GetProperty("status").GetString().Should().Be("under_review");
        detail.GetProperty("openedById").GetInt64().Should().Be(await UserIdOf(buyer.Phone));
        detail.GetProperty("againstUserId").GetInt64().Should().Be(await UserIdOf(seller.Phone));
        detail.GetProperty("role").GetString().Should().Be("buyer");
        (await DealStatusOf(buyer, dealId)).Should().Be("inspection");
    }

    [Fact]
    public async Task Buyer_opens_dispute_against_seller_and_second_open_conflicts()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);

        await OpenDispute(buyer, dealId);

        var detail = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        detail.GetProperty("openedById").GetInt64().Should().Be(await UserIdOf(buyer.Phone));
        detail.GetProperty("againstUserId").GetInt64().Should().Be(await UserIdOf(seller.Phone));

        var again = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "Trying to open a second dispute." });
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(again)).Should().Be("DEAL_DISPUTED");

        var sellerTry = await Post(seller.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "The seller still cannot open." });
        sellerTry.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(sellerTry)).Should().Be("DEAL_ACTION_NOT_ALLOWED");
    }

    [Fact]
    public async Task Open_dispute_response_returns_created_at_and_reason_names()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);

        var r = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "The item arrived damaged." });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());

        var data = await Data(r);
        data.GetProperty("status").GetString().Should().Be("under_review");
        // No Accept-Language header: the default language is English.
        data.GetProperty("statusText").GetString().Should().Be("Under review");
        data.GetProperty("number").GetString().Should().Be($"DSP-{dealId:D6}");
        DateTime.TryParse(data.GetProperty("createdAt").GetString(), out var createdAt).Should().BeTrue();
        createdAt.Should().NotBe(default);
        data.GetProperty("reasonNameAr").GetString().Should().Be("لم أستلم المنتج");
        data.GetProperty("reasonNameEn").GetString().Should().Be("I did not receive the product");

        // The same open with Accept-Language: ar returns the same code but
        // the Arabic display text. A second open on the same deal conflicts,
        // so the Arabic case needs its own deal.
        var sellerAr = await NewUser();
        var dealIdAr = await InspectionDeal(buyer, sellerAr);

        var rAr = await PostWithLanguage(buyer.Client, $"/api/v1/deals/{dealIdAr}/dispute",
            new { reasonId = DisputeReason, details = "The item arrived damaged." }, "ar");
        rAr.StatusCode.Should().Be(HttpStatusCode.Created, await rAr.Content.ReadAsStringAsync());

        var dataAr = await Data(rAr);
        dataAr.GetProperty("status").GetString().Should().Be("under_review");
        dataAr.GetProperty("statusText").GetString().Should().Be("قيد المراجعة");
        dataAr.GetProperty("number").GetString().Should().Be($"DSP-{dealIdAr:D6}");
        DateTime.TryParse(dataAr.GetProperty("createdAt").GetString(), out var createdAtAr).Should().BeTrue();
        createdAtAr.Should().NotBe(default);
        dataAr.GetProperty("reasonNameAr").GetString().Should().Be("لم أستلم المنتج");
        dataAr.GetProperty("reasonNameEn").GetString().Should().Be("I did not receive the product");
    }

    [Fact]
    public async Task Buyer_opens_dispute_with_an_attachment()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);

        var fileId = await UploadDisputeFile(buyer);
        var disputeId = await OpenDispute(buyer, dealId, new[] { fileId });

        var detail = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        detail.GetProperty("attachments").GetArrayLength().Should().Be(1);
        detail.GetProperty("attachments")[0].GetProperty("fileName").GetString().Should().Be("damage.png");

        // The attachment is linked to the real dispute id (not a temporary EF key).
        var linked = await Db(db => db.DisputeAttachments.AsNoTracking()
            .CountAsync(a => a.DisputeId == disputeId));
        linked.Should().Be(1);
    }

    [Fact]
    public async Task Opening_with_six_files_is_rejected()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);

        var six = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid().ToString()).ToArray();
        var r = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute",
            new { reasonId = DisputeReason, details = "Too many files.", filePublicIds = six });
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(r)).Should().Be("INVALID_VALUE");

        // Nothing opened.
        var none = await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute");
        none.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(none)).Should().Be("DISPUTE_NOT_FOUND");
    }

    [Fact]
    public async Task Messages_are_visible_only_to_the_buyer_and_the_admin_the_seller_sees_the_reason_and_details()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        var disputeId = await OpenDispute(buyer, dealId);

        var buyerMessage = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute/messages",
            new { message = "The screen is cracked." });
        buyerMessage.StatusCode.Should().Be(HttpStatusCode.Created, await buyerMessage.Content.ReadAsStringAsync());
        (await Data(buyerMessage)).GetProperty("senderType").GetString().Should().Be("buyer");

        // The thread is buyer ↔ admin only: the seller cannot post in it.
        var sellerMessage = await Post(seller.Client, $"/api/v1/deals/{dealId}/dispute/messages",
            new { message = "It was fine when I shipped it." });
        sellerMessage.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(sellerMessage)).Should().Be("DEAL_ACTION_NOT_ALLOWED");

        // The admin mediates in the thread: a visible message reaches the buyer,
        // an internal note reaches nobody but the admins.
        var admin = await AdminOperator();

        var adminMessage = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/messages",
            new { message = "Please send photos of the damage.", isInternalNote = false });
        adminMessage.StatusCode.Should().Be(HttpStatusCode.Created, await adminMessage.Content.ReadAsStringAsync());
        (await Data(adminMessage)).GetProperty("senderType").GetString().Should().Be("admin");

        var internalNote = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/messages",
            new { message = "Check the delivery photos.", isInternalNote = true });
        internalNote.StatusCode.Should().Be(HttpStatusCode.Created, await internalNote.Content.ReadAsStringAsync());
        (await Data(internalNote)).GetProperty("isInternalNote").GetBoolean().Should().BeTrue();

        // The buyer sees only its own message plus the admin's visible one —
        // never the internal note.
        var buyerView = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        buyerView.GetProperty("messages").GetArrayLength().Should().Be(2);
        buyerView.GetProperty("messages")[0].GetProperty("senderType").GetString().Should().Be("buyer");
        buyerView.GetProperty("messages")[1].GetProperty("senderType").GetString().Should().Be("admin");

        // The seller sees no thread — no messages, no attachments, no
        // actions — but he does see what the dispute is about: the reason
        // and the details (Shahd, 16 Nov 2026).
        var sellerView = await Data(await seller.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        sellerView.GetProperty("role").GetString().Should().Be("seller");
        sellerView.GetProperty("messages").GetArrayLength().Should().Be(0);
        sellerView.GetProperty("attachments").GetArrayLength().Should().Be(0);
        sellerView.GetProperty("availableActions").GetArrayLength().Should().Be(0);
        sellerView.GetProperty("details").GetString().Should().Be("The item arrived damaged.");
        sellerView.GetProperty("reasonId").GetInt64().Should().Be(DisputeReason);
        sellerView.GetProperty("reasonNameAr").GetString().Should().Be("لم أستلم المنتج");
        sellerView.GetProperty("reasonNameEn").GetString().Should().Be("I did not receive the product");
        sellerView.GetProperty("number").GetString().Should().Be($"DSP-{dealId:D6}");
        sellerView.GetProperty("status").GetString().Should().Be("under_review");

        // The admin sees everything, including the internal note, attributed to no app user.
        var adminView = await AdminDisputeDetail(admin, disputeId);
        adminView.GetProperty("messages").GetArrayLength().Should().Be(3);
        adminView.GetProperty("messages")[2].GetProperty("isInternalNote").GetBoolean().Should().BeTrue();
        adminView.GetProperty("messages")[2].GetProperty("senderName").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Admin_request_info_then_execute_agreement_full_refund()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        var info = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/request-info",
            new { note = "Please upload a photo of the damage.", deadlineDays = 3 });
        info.StatusCode.Should().Be(HttpStatusCode.OK, await info.Content.ReadAsStringAsync());
        (await Data(info)).GetProperty("status").GetString().Should().Be("awaiting_info");

        // A party answering moves the dispute back to review.
        var reply = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute/messages",
            new { message = "Photo attached." });
        reply.StatusCode.Should().Be(HttpStatusCode.Created, await reply.Content.ReadAsStringAsync());
        var afterReply = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        afterReply.GetProperty("status").GetString().Should().Be("under_review");

        // The admin executes what the parties agreed — the note records their agreement.
        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "RefundBuyer", note = "The buyer and the seller agreed on a full refund." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        var execution = await Data(executed);
        execution.GetProperty("resolution").GetString().Should().Be("refund_buyer");
        execution.GetProperty("sellerAmount").GetDecimal().Should().Be(0m);
        execution.GetProperty("buyerAmount").GetDecimal().Should().Be(1000m);
        execution.GetProperty("feeAmount").GetDecimal().Should().Be(50m);
        execution.GetProperty("dealStatus").GetString().Should().Be("refunded");

        // Full refund: the buyer gets the whole funded amount back, no fee is taken.
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(1000m);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(0m);
        (await DisputeTransactionCount(dealId)).Should().Be(1);
        (await DealStatusOf(buyer, dealId)).Should().Be("refunded");

        var detail = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        detail.GetProperty("status").GetString().Should().Be("closed");
        detail.GetProperty("resolution").GetString().Should().Be("refund_buyer");
        detail.GetProperty("messages")[2].GetProperty("message").GetString().Should().Contain("Agreement between the parties");
    }

    [Fact]
    public async Task Admin_execute_agreement_partial_split_executes_once_and_second_execution_conflicts()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "Partial", sellerPercent = 60, note = "The parties agreed on a 60/40 split." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        var execution = await Data(executed);
        execution.GetProperty("sellerAmount").GetDecimal().Should().Be(550m);
        execution.GetProperty("buyerAmount").GetDecimal().Should().Be(400m);

        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(550m);
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(400m);
        (await DisputeTransactionCount(dealId)).Should().Be(1);
        (await DealStatusOf(buyer, dealId)).Should().Be("released");

        var replay = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "Partial", sellerPercent = 60, note = "The parties agreed on a 60/40 split." });
        replay.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(replay)).Should().Be("DISPUTE_ALREADY_RESOLVED");
        (await DisputeTransactionCount(dealId)).Should().Be(1);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(550m);
    }

    [Fact]
    public async Task Admin_execute_agreement_full_release_executes()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "ReleaseSeller", note = "The buyer and the seller agreed the seller keeps the amount." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        var execution = await Data(executed);
        execution.GetProperty("resolution").GetString().Should().Be("release_seller");
        execution.GetProperty("sellerAmount").GetDecimal().Should().Be(950m);
        execution.GetProperty("buyerAmount").GetDecimal().Should().Be(0m);
        execution.GetProperty("dealStatus").GetString().Should().Be("released");

        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(0m);
        (await DealStatusOf(buyer, dealId)).Should().Be("released");
    }

    [Fact]
    public async Task Admin_send_documents_keeps_dispute_open_and_escrow_frozen()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        // The admin uploads the court documents, then sends them: the files are
        // attached to an admin message with no text — no sentence, no note.
        var fileId = await UploadAdminFile(admin);
        var sent = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/send-documents",
            new { filePublicIds = new[] { fileId } });
        sent.StatusCode.Should().Be(HttpStatusCode.OK, await sent.Content.ReadAsStringAsync());
        (await Data(sent)).GetProperty("status").GetString().Should().Be("under_review");

        // The buyer sees an admin message with the file and no text; the seller sees nothing.
        var buyerView = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        buyerView.GetProperty("messages").GetArrayLength().Should().Be(1);
        buyerView.GetProperty("messages")[0].GetProperty("message").ValueKind.Should().Be(JsonValueKind.Null);
        buyerView.GetProperty("messages")[0].GetProperty("attachments").GetArrayLength().Should().Be(1);
        buyerView.GetProperty("messages")[0].GetProperty("attachments")[0].GetProperty("fileName").GetString().Should().Be("court-documents.png");

        var sellerView = await Data(await seller.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        sellerView.GetProperty("messages").GetArrayLength().Should().Be(0);

        (await DisputeTransactionCount(dealId)).Should().Be(0);
        (await DealStatusOf(buyer, dealId)).Should().Be("inspection");

        // Once the agreement is executed and the dispute closes, sending documents is refused.
        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "RefundBuyer", note = "The buyer and the seller agreed on a full refund." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());

        var again = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/send-documents",
            new { filePublicIds = new[] { fileId } });
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(again)).Should().Be("DISPUTE_ALREADY_RESOLVED");
    }

    [Fact]
    public async Task Non_participant_cannot_see_or_message_dispute_and_non_operator_cannot_execute_agreement()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var stranger = await NewUser();
        var detail = await stranger.Client.GetAsync($"/api/v1/deals/{dealId}/dispute");
        detail.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(detail)).Should().Be("DEAL_NOT_FOUND");

        var message = await Post(stranger.Client, $"/api/v1/deals/{dealId}/dispute/messages",
            new { message = "Let me in." });
        message.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(message)).Should().Be("DEAL_NOT_FOUND");

        var disputeId = await DisputeIdOf(buyer, dealId);
        var execute = await Post(stranger.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "ReleaseSeller", note = "Not an operator." });
        execute.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(execute)).Should().Be("ADMIN_FORBIDDEN");
    }

    // ------------------------------------------------------------------ post-completion disputes (3-day window)

    [Fact]
    public async Task Buyer_opens_dispute_within_3_days_after_completion()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);

        // The completed deal offers the dispute action to the buyer.
        (await AvailableActionsOf(buyer, dealId)).Should().Contain("dispute");

        var disputeId = await OpenDispute(buyer, dealId);
        (await DealStatusOf(buyer, dealId)).Should().Be("released");

        var detail = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}/dispute"));
        detail.GetProperty("id").GetInt64().Should().Be(disputeId);

        // The escrow hold stays released: nothing was frozen — the money is with the seller.
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(0m);
    }

    [Fact]
    public async Task Buyer_cannot_open_dispute_more_than_3_days_after_completion()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);

        try
        {
            factory.Clock.Advance(TimeSpan.FromDays(4));

            // The button is gone too: no dispute action on the completed deal.
            (await AvailableActionsOf(buyer, dealId)).Should().NotContain("dispute");

            var late = await Post(buyer.Client, $"/api/v1/deals/{dealId}/dispute",
                new { reasonId = DisputeReason, details = "Too late to dispute." });
            late.StatusCode.Should().Be(HttpStatusCode.OK);
            ErrorCode(await Json(late)).Should().Be("DEAL_DISPUTE_WINDOW_EXPIRED");
        }
        finally
        {
            factory.Clock.Reset();
        }

        (await DealStatusOf(buyer, dealId)).Should().Be("released");
    }

    [Fact]
    public async Task Admin_execute_agreement_refund_after_completion_takes_money_back_from_seller_wallet()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        // The seller already has the release (amount - fee).
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "RefundBuyer", note = "The buyer and the seller agreed on a full refund." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        var execution = await Data(executed);
        execution.GetProperty("resolution").GetString().Should().Be("refund_buyer");
        execution.GetProperty("sellerAmount").GetDecimal().Should().Be(0m);
        execution.GetProperty("buyerAmount").GetDecimal().Should().Be(1000m);
        execution.GetProperty("feeAmount").GetDecimal().Should().Be(50m);
        execution.GetProperty("dealStatus").GetString().Should().Be("refunded");

        // The buyer is whole (full amount back, fee reversed); the seller's wallet is emptied.
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(1000m);
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(0m);
        (await PostReleaseDisputeTransactionCount(dealId)).Should().Be(1);
        (await DealStatusOf(buyer, dealId)).Should().Be("refunded");
    }

    [Fact]
    public async Task Admin_execute_agreement_partial_after_completion_moves_only_buyer_share_from_seller()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "Partial", sellerPercent = 60, note = "The parties agreed on a 60/40 split." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        var execution = await Data(executed);
        execution.GetProperty("sellerAmount").GetDecimal().Should().Be(0m);
        execution.GetProperty("buyerAmount").GetDecimal().Should().Be(400m);

        // Same split as a pre-release partial: the seller keeps 550, the buyer gets 400.
        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(550m);
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(400m);
        (await PostReleaseDisputeTransactionCount(dealId)).Should().Be(1);
        (await DealStatusOf(buyer, dealId)).Should().Be("released");
    }

    [Fact]
    public async Task Admin_execute_agreement_release_after_completion_moves_no_money()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);

        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "ReleaseSeller", note = "The buyer and the seller agreed the seller keeps the amount." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        var execution = await Data(executed);
        execution.GetProperty("sellerAmount").GetDecimal().Should().Be(0m);
        execution.GetProperty("buyerAmount").GetDecimal().Should().Be(0m);
        execution.GetProperty("dealStatus").GetString().Should().Be("released");

        (await WalletBalanceOf(await UserIdOf(seller.Phone))).Should().Be(950m);
        (await WalletBalanceOf(await UserIdOf(buyer.Phone))).Should().Be(0m);
        (await PostReleaseDisputeTransactionCount(dealId)).Should().Be(0);
        (await DealStatusOf(buyer, dealId)).Should().Be("released");
    }

    private static async Task<JsonElement> MyTickets(Party who, string status)
        => await Data(await who.Client.GetAsync($"/api/v1/support/tickets?status={status}"));

    private static async Task<JsonElement> TicketDetail(Party who, long ticketId)
        => await Data(await who.Client.GetAsync($"/api/v1/support/tickets/{ticketId}"));

    private static JsonElement TicketWithSubject(JsonElement tickets, string fragment)
        => tickets.EnumerateArray().First(t => t.GetProperty("subject").GetString()!.Contains(fragment));

    private static async Task<IReadOnlyList<long>> DealIdsInTab(Party who, string tab)
        => (await Data(await who.Client.GetAsync("/api/v1/deals?tab=" + tab)))
            .EnumerateArray().Select(i => i.GetProperty("id").GetInt64()).ToList();

    // ------------------------------------------------------------------ dispute stays in place (Dec 2026)

    [Fact]
    public async Task Dispute_keeps_inspection_deal_in_place_and_opens_a_support_ticket()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);

        // Before the dispute: the buyer can release or dispute, and the badge counts down.
        (await AvailableActionsOf(buyer, dealId)).Should().BeEquivalentTo(["release", "dispute"]);
        var before = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}"));
        before.GetProperty("badge").ValueKind.Should().NotBe(JsonValueKind.Null);

        await OpenDispute(buyer, dealId);

        // The deal stays Inspection — in the In Progress tab, not Completed — and
        // offers no actions while the dispute is open. The badge keeps counting
        // down to the inspection deadline during the dispute (13 Dec 2026).
        (await DealStatusOf(buyer, dealId)).Should().Be("inspection");
        (await DealIdsInTab(buyer, "in_progress")).Should().Contain(dealId);
        (await DealIdsInTab(buyer, "completed")).Should().NotContain(dealId);
        (await AvailableActionsOf(buyer, dealId)).Should().BeEmpty();
        var during = await Data(await buyer.Client.GetAsync($"/api/v1/deals/{dealId}"));
        during.GetProperty("badge").ValueKind.Should().NotBe(JsonValueKind.Null);

        // The dispute is visible under the buyer's requests, linked to the deal.
        var ticket = TicketWithSubject(await MyTickets(buyer, "open"), $"DSP-{dealId:D6}");
        var ticketDetail = await TicketDetail(buyer, ticket.GetProperty("id").GetInt64());
        ticketDetail.GetProperty("dealId").GetInt64().Should().Be(dealId);
        ticketDetail.GetProperty("status").GetString().Should().Be("open");
        ticketDetail.GetProperty("messages").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Dispute_ticket_reply_comes_from_latest_visible_admin_dispute_message()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        var disputeId = await OpenDispute(buyer, dealId);
        var admin = await AdminTestKit.CreateAsync(factory,
            "admin.disputes.view", "admin.disputes.decide", "admin.support.manage");

        var ticket = TicketWithSubject(await MyTickets(buyer, "open"), $"DSP-{dealId:D6}");
        var ticketId = ticket.GetProperty("id").GetInt64();
        (await TicketDetail(buyer, ticketId)).GetProperty("reply").ValueKind
            .Should().Be(JsonValueKind.Null);

        var visible = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/messages",
            new { message = "We are reviewing your dispute.", isInternalNote = false });
        visible.StatusCode.Should().Be(HttpStatusCode.Created, await visible.Content.ReadAsStringAsync());

        var internalNote = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/messages",
            new { message = "Internal only.", isInternalNote = true });
        internalNote.StatusCode.Should().Be(HttpStatusCode.Created, await internalNote.Content.ReadAsStringAsync());

        var detail = await TicketDetail(buyer, ticketId);
        detail.GetProperty("isDispute").GetBoolean().Should().BeTrue();
        var reply = detail.GetProperty("reply");
        reply.GetProperty("adminReply").GetString().Should().Be("We are reviewing your dispute.");
        reply.GetProperty("adminName").GetString().Should().NotBeNullOrEmpty();
        reply.GetProperty("fileUrl").ValueKind.Should().Be(JsonValueKind.Null);
        reply.GetProperty("createdAt").GetString().Should().NotBeNullOrEmpty();

        // A newer reply written in the ticket thread remains the one reply.
        var ticketReply = await Post(admin.Client, $"/api/v1/admin/support/tickets/{ticketId}/messages",
            new { message = "Latest ticket reply." });
        ticketReply.StatusCode.Should().Be(HttpStatusCode.Created, await ticketReply.Content.ReadAsStringAsync());
        (await TicketDetail(buyer, ticketId)).GetProperty("reply")
            .GetProperty("adminReply").GetString().Should().Be("Latest ticket reply.");
    }

    [Fact]
    public async Task Dispute_after_completion_keeps_deal_completed_and_opens_a_support_ticket()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);

        (await AvailableActionsOf(buyer, dealId)).Should().Contain("dispute");

        await OpenDispute(buyer, dealId);

        // The deal stays Released — in the Completed tab — and offers no actions
        // while the dispute is open: no rate, and no second dispute.
        (await DealStatusOf(buyer, dealId)).Should().Be("released");
        (await DealIdsInTab(buyer, "completed")).Should().Contain(dealId);
        (await DealIdsInTab(buyer, "in_progress")).Should().NotContain(dealId);
        (await AvailableActionsOf(buyer, dealId)).Should().BeEmpty();

        var ticket = TicketWithSubject(await MyTickets(buyer, "open"), $"DSP-{dealId:D6}");
        (await TicketDetail(buyer, ticket.GetProperty("id").GetInt64()))
            .GetProperty("dealId").GetInt64().Should().Be(dealId);
    }

    [Fact]
    public async Task Release_rating_and_auto_release_blocked_while_dispute_open_then_rating_allowed_after_resolution()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        // Manual release is refused while the dispute is open.
        var release = await Post(buyer.Client, $"/api/v1/deals/{dealId}/release", null, Key());
        release.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(release)).Should().Be("DEAL_DISPUTED");

        // The automatic release is refused too: the sweep never lists the deal,
        // and a direct auto-release attempt fails.
        factory.Clock.Advance(TimeSpan.FromHours(25));
        try
        {
            using var scope = factory.Services.CreateScope();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var due = await sender.Send(new GetDueDealsQuery());
            due.IsSuccess.Should().BeTrue(due.Error.Code);
            due.Value.ReleaseDealIds.Should().NotContain(dealId);
            var auto = await sender.Send(new AutoReleaseDealCommand(dealId));
            auto.IsFailure.Should().BeTrue();
            auto.Error.Code.Should().Be("DEAL_DISPUTED");
        }
        finally
        {
            factory.Clock.Reset();
        }

        // Once the dispute resolves to the seller, the deal is released and the
        // buyer may rate it (as before: a resolved dispute does not block rating).
        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);
        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "ReleaseSeller", note = "The buyer and the seller agreed the seller keeps the amount." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());
        (await DealStatusOf(buyer, dealId)).Should().Be("released");
        (await AvailableActionsOf(buyer, dealId)).Should().Contain("rate");

        var rating = await Post(buyer.Client, $"/api/v1/deals/{dealId}/rating", new { stars = 5 });
        rating.StatusCode.Should().Be(HttpStatusCode.Created, await rating.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Rating_is_blocked_while_post_completion_dispute_open()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await ReleasedDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var rating = await Post(buyer.Client, $"/api/v1/deals/{dealId}/rating", new { stars = 5 });
        rating.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(rating)).Should().Be("DEAL_DISPUTED");
    }

    [Fact]
    public async Task Ticket_closes_when_dispute_resolves()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        var dealId = await InspectionDeal(buyer, seller);
        await OpenDispute(buyer, dealId);

        var ticket = TicketWithSubject(await MyTickets(buyer, "open"), $"DSP-{dealId:D6}");
        var ticketId = ticket.GetProperty("id").GetInt64();

        var admin = await AdminOperator();
        var disputeId = await DisputeIdOf(buyer, dealId);
        var executed = await Post(admin.Client, $"/api/v1/admin/disputes/{disputeId}/execute-agreement",
            new { resolution = "RefundBuyer", note = "The buyer and the seller agreed on a full refund." });
        executed.StatusCode.Should().Be(HttpStatusCode.OK, await executed.Content.ReadAsStringAsync());

        // The ticket closed with the dispute: gone from open, present in closed.
        (await MyTickets(buyer, "open")).EnumerateArray()
            .Select(t => t.GetProperty("subject").GetString()!)
            .Should().NotContain(s => s.Contains($"DSP-{dealId:D6}"));
        var closed = TicketWithSubject(await MyTickets(buyer, "closed"), $"DSP-{dealId:D6}");
        closed.GetProperty("id").GetInt64().Should().Be(ticketId);
        (await TicketDetail(buyer, ticketId)).GetProperty("status").GetString().Should().Be("closed");
    }
}
