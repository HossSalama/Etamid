using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Etamid.Application.Common.Interfaces;
using Etamid.Domain.Config;
using Etamid.Domain.Identity.ValueObjects;
using Etamid.Domain.Money;
using Etamid.Infrastructure.Payments;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Etamid.Api.IntegrationTests;

/// <summary>
/// Wallet v1: locked until activation, balance + held + ledger history,
/// withdrawal to the registered bank account with operator approval and a
/// manual bank transfer confirmed by reference.
/// </summary>
public class WalletTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private const string IbanRajhi = "SA6180000000608010167542";
    // Distinct valid Rajhi IBANs: tests in one class share one database, and
    // saving the same IBAN for two users is an IBAN_EXISTS conflict, so each bank-saving test
    // needs its own (all pass the mod-97 check, bank code 80 = Al Rajhi).
    private const string IbanRajhi2 = "SA7380000000608010167520";
    private const string IbanRajhi3 = "SA6780000000608010167531";
    private const string IbanRajhi4 = "SA7480000000608010167599";
    private const string IbanRajhi5 = "SA5280000000608010167510";
    private const string IbanRajhi6 = "SA2580000000608010167511";
    private const string IbanRajhi7 = "SA9580000000608010167512";
    private static int _counter = 9000;

    private readonly HttpClient _anon = factory.CreateClient();

    private sealed record Party(HttpClient Client, string Phone);

    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private async Task<Party> NewUser()
    {
        var n = Interlocked.Increment(ref _counter);
        var local = $"05099{n:D5}";
        var email = $"wallet.{n}@example.com";

        var registration = await _anon.PostAsJsonAsync("/api/v1/auth/register/individual",
            new { username = "Wallet User " + n, phone = local, email, password = Password, acceptTerms = true });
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

    // Test-only: put an already-active wallet back to inactive, so the
    // login-activation path can be exercised on its own.
    private async Task DeactivateWalletAsync(string phone)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        PhoneNumber.TryParse(phone, out var parsed).Should().BeTrue();
        var user = await db.Users.FirstAsync(u => u.PhoneNormalized == parsed!.E164);
        var wallet = await db.Wallets.FirstAsync(w => w.UserId == user.Id);
        wallet.Activated = false;
        wallet.ActivatedAt = null;
        await db.SaveChangesAsync();
    }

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
        (await Post(seller.Client, $"/api/v1/deals/{id}/deliver")).StatusCode.Should().Be(HttpStatusCode.OK);
        var release = await Post(buyer.Client, $"/api/v1/deals/{id}/release", null, Key());
        release.StatusCode.Should().Be(HttpStatusCode.OK, await release.Content.ReadAsStringAsync());
        return id;
    }

    private async Task<long> UserIdOf(string phone)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        return await db.Users.AsNoTracking().Where(u => u.Phone == phone).Select(u => u.Id).FirstAsync();
    }

    // Test-only: write one ledger row straight to the database, so the
    // category mapping can be checked without driving a whole dispute
    // through the API. A refund and a partial split both credit the buyer;
    // only the deal row tells the partial one apart from a seller's release.
    private async Task SeedLedgerEntryAsync(string phone, LedgerTransactionType type, LedgerDirection direction, decimal amount, long? dealId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        var userId = await db.Users.AsNoTracking().Where(u => u.Phone == phone).Select(u => u.Id).FirstAsync();
        var wallet = await db.Wallets.FirstAsync(w => w.UserId == userId);
        var tx = new LedgerTransaction
        {
            PublicId = Guid.NewGuid(),
            Type = type,
            DealId = dealId,
            Description = "Test seed",
            IdempotencyKey = "test-seed-" + Guid.NewGuid().ToString("N"),
            CreatedByType = CreatedByType.System
        };
        db.LedgerTransactions.Add(tx);
        await db.SaveChangesAsync();
        db.LedgerEntries.Add(new LedgerEntry
        {
            TransactionId = tx.Id,
            AccountId = wallet.LedgerAccountId,
            Direction = direction,
            Amount = amount,
            BalanceAfter = amount
        });
        await db.SaveChangesAsync();
    }

    private static async Task<JsonElement> Data(HttpResponseMessage r) => (await Json(r)).GetProperty("data");

    private static string ErrorCode(JsonElement root)
        => root.GetProperty("errors")[0].GetProperty("code").GetString()!;

    [Fact]
    public async Task Wallet_is_active_right_after_email_verification()
    {
        // NewUser registers + verifies: registration signs the user straight
        // in, so the wallet must already be active — no separate activate call.
        var user = await NewUser();

        var wallet = await Data(await user.Client.GetAsync("/api/v1/me/wallet"));
        wallet.GetProperty("activated").GetBoolean().Should().BeTrue();
        wallet.GetProperty("availableBalance").GetDecimal().Should().Be(0m);
        wallet.GetProperty("escrowHeld").GetDecimal().Should().Be(0m);
        // Fresh user, no bank account saved yet.
        wallet.GetProperty("bankAccountHolderName").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Login_activates_wallet()
    {
        var user = await NewUser();
        await DeactivateWalletAsync(user.Phone);

        var login = await _anon.PostAsJsonAsync("/api/v1/auth/login", new { phone = user.Phone, password = Password });
        login.StatusCode.Should().Be(HttpStatusCode.OK, await login.Content.ReadAsStringAsync());
        var token = (await Json(login)).GetProperty("data").GetProperty("accessToken").GetString()!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var wallet = await Data(await client.GetAsync("/api/v1/me/wallet"));
        wallet.GetProperty("activated").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Inactive_wallet_hides_balances_and_activates()
    {
        var user = await NewUser();
        await DeactivateWalletAsync(user.Phone);

        var before = await Data(await user.Client.GetAsync("/api/v1/me/wallet"));
        before.GetProperty("activated").GetBoolean().Should().BeFalse();
        before.GetProperty("availableBalance").ValueKind.Should().Be(JsonValueKind.Null);
        before.GetProperty("escrowHeld").ValueKind.Should().Be(JsonValueKind.Null);

        var activate = await Post(user.Client, "/api/v1/me/wallet/activate");
        activate.StatusCode.Should().Be(HttpStatusCode.OK, await activate.Content.ReadAsStringAsync());
        var activated = await Data(activate);
        activated.GetProperty("activated").GetBoolean().Should().BeTrue();
        activated.GetProperty("availableBalance").GetDecimal().Should().Be(0m);
        activated.GetProperty("escrowHeld").GetDecimal().Should().Be(0m);

        var again = await Data(await user.Client.GetAsync("/api/v1/me/wallet"));
        again.GetProperty("activated").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Release_credits_balance_and_history()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);

        // The release creates the wallet but leaves it locked: activate first.
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var wallet = await Data(await seller.Client.GetAsync("/api/v1/me/wallet"));
        // Deal 1000 minus the default fixed platform fee of 50.
        wallet.GetProperty("availableBalance").GetDecimal().Should().Be(950m);
        wallet.GetProperty("escrowHeld").GetDecimal().Should().Be(0m);

        var tx = await Json(await seller.Client.GetAsync("/api/v1/me/wallet/transactions"));
        tx.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(1);
        var entry = tx.GetProperty("data")[0];
        entry.GetProperty("type").GetString().Should().Be("escrow_release");
        entry.GetProperty("direction").GetString().Should().Be("credit");
        entry.GetProperty("category").GetString().Should().Be("release");
        entry.GetProperty("amount").GetDecimal().Should().Be(950m);
        entry.GetProperty("balanceAfter").GetDecimal().Should().Be(950m);
    }

    [Fact]
    public async Task Transactions_categorize_refund_and_partial_split()
    {
        var buyer = await NewUser();
        var seller = await NewUser();

        // A real deal row, so the handler can see who the buyer is: the
        // partial-split credit below arrives under an escrow_release
        // transaction, exactly like a seller's release.
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = buyer.Phone, description = "iPhone in good condition",
            amount = 1000m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var dealId = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();
        (await Post(buyer.Client, $"/api/v1/deals/{dealId}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        await SeedLedgerEntryAsync(buyer.Phone, LedgerTransactionType.EscrowRefund, LedgerDirection.Credit, 1250m, null);
        await SeedLedgerEntryAsync(buyer.Phone, LedgerTransactionType.EscrowRelease, LedgerDirection.Credit, 400m, dealId);

        var tx = await Json(await buyer.Client.GetAsync("/api/v1/me/wallet/transactions"));
        tx.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(2);
        var rows = tx.GetProperty("data").EnumerateArray().ToList();
        var refund = rows.First(e => e.GetProperty("type").GetString() == "escrow_refund");
        refund.GetProperty("direction").GetString().Should().Be("credit");
        refund.GetProperty("category").GetString().Should().Be("refund");
        refund.GetProperty("amount").GetDecimal().Should().Be(1250m);
        var partial = rows.First(e => e.GetProperty("type").GetString() == "escrow_release");
        partial.GetProperty("direction").GetString().Should().Be("credit");
        partial.GetProperty("category").GetString().Should().Be("refund");
        partial.GetProperty("amount").GetDecimal().Should().Be(400m);
    }

    [Fact]
    public async Task Withdrawal_full_flow_with_operator()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var save = await seller.Client.PutAsJsonAsync("/api/v1/me/bank-account", new { holderName = "Wallet Seller", iban = IbanRajhi });
        save.StatusCode.Should().Be(HttpStatusCode.OK, await save.Content.ReadAsStringAsync());

        var key = Key();
        var request = await Post(seller.Client, "/api/v1/me/wallet/withdrawals", new { amount = 400m, idempotencyKey = key });
        request.StatusCode.Should().Be(HttpStatusCode.Created, await request.Content.ReadAsStringAsync());
        var created = await Data(request);
        created.GetProperty("status").GetString().Should().Be("pending");
        created.GetProperty("ibanSnapshotMasked").GetString().Should().EndWith("7542");
        var withdrawalId = created.GetProperty("id").GetInt64();

        // Replayed key returns the same request, never a second one.
        var replay = await Post(seller.Client, "/api/v1/me/wallet/withdrawals", new { amount = 400m, idempotencyKey = key });
        (await Data(replay)).GetProperty("id").GetInt64().Should().Be(withdrawalId);

        // Approve-only flow: approving completes the withdrawal at once —
        // no bank reference, no second step — and needs no complete permission.
        var operatorUser = await AdminTestKit.CreateAsync(factory,
            "admin.withdrawals.view", "admin.withdrawals.approve");

        var approve = await Post(operatorUser.Client, $"/api/v1/admin/withdrawals/{withdrawalId}/approve");
        approve.StatusCode.Should().Be(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());
        var done = await Data(approve);
        done.GetProperty("status").GetString().Should().Be("completed");
        done.GetProperty("bankReference").GetString().Should().BeNull();
        done.GetProperty("processedAt").GetString().Should().NotBeNull();
        done.GetProperty("approvedAt").GetString().Should().NotBeNull();

        // The old second step is gone: a completed withdrawal cannot be completed again.
        var completer = await AdminTestKit.CreateAsync(factory,
            "admin.withdrawals.view", "admin.withdrawals.approve", "admin.withdrawals.complete");
        var complete = await Post(completer.Client, $"/api/v1/admin/withdrawals/{withdrawalId}/complete",
            new { bankReference = "TRF-123" });
        ErrorCode(await Json(complete)).Should().Be("WALLET_INVALID_STATE");

        var wallet = await Data(await seller.Client.GetAsync("/api/v1/me/wallet"));
        wallet.GetProperty("availableBalance").GetDecimal().Should().Be(550m);
        wallet.GetProperty("bankAccountHolderName").GetString().Should().Be("Wallet Seller");

        var tx = await Json(await seller.Client.GetAsync("/api/v1/me/wallet/transactions"));
        tx.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(2);
        var debit = tx.GetProperty("data")[0];
        debit.GetProperty("type").GetString().Should().Be("withdrawal");
        debit.GetProperty("direction").GetString().Should().Be("debit");
        debit.GetProperty("category").GetString().Should().Be("withdrawal");
        debit.GetProperty("amount").GetDecimal().Should().Be(400m);
        debit.GetProperty("balanceAfter").GetDecimal().Should().Be(550m);
    }

    [Fact]
    public async Task Withdrawal_validation()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var save = await seller.Client.PutAsJsonAsync("/api/v1/me/bank-account", new { holderName = "Wallet Seller", iban = IbanRajhi2 });
        save.StatusCode.Should().Be(HttpStatusCode.OK);

        var tooMuch = await Post(seller.Client, "/api/v1/me/wallet/withdrawals", new { amount = 10000m, idempotencyKey = Key() });
        tooMuch.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(tooMuch)).Should().Be("WALLET_INSUFFICIENT_BALANCE");

        var noBank = await NewUser();
        (await Post(noBank.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var noBankReq = await Post(noBank.Client, "/api/v1/me/wallet/withdrawals", new { amount = 10m, idempotencyKey = Key() });
        noBankReq.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(noBankReq)).Should().Be("WALLET_BANK_ACCOUNT_REQUIRED");

        var inactive = await NewUser();
        await DeactivateWalletAsync(inactive.Phone);
        var inactiveReq = await Post(inactive.Client, "/api/v1/me/wallet/withdrawals", new { amount = 10m, idempotencyKey = Key() });
        inactiveReq.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(inactiveReq)).Should().Be("WALLET_NOT_ACTIVATED");
        var inactiveTx = await inactive.Client.GetAsync("/api/v1/me/wallet/transactions");
        inactiveTx.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Admin_requires_operator()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var save = await seller.Client.PutAsJsonAsync("/api/v1/me/bank-account", new { holderName = "Wallet Seller", iban = IbanRajhi3 });
        save.StatusCode.Should().Be(HttpStatusCode.OK);
        var request = await Post(seller.Client, "/api/v1/me/wallet/withdrawals", new { amount = 100m, idempotencyKey = Key() });
        var withdrawalId = (await Data(request)).GetProperty("id").GetInt64();

        var stranger = await NewUser();
        var denied = await Post(stranger.Client, $"/api/v1/admin/withdrawals/{withdrawalId}/approve");
        denied.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(denied)).Should().Be("ADMIN_FORBIDDEN");

        var operatorUser = await AdminTestKit.CreateAsync(factory,
            "admin.withdrawals.view", "admin.withdrawals.approve", "admin.withdrawals.complete");
        var missing = await Post(operatorUser.Client, "/api/v1/admin/withdrawals/999999999/approve");
        missing.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(missing)).Should().Be("WALLET_WITHDRAWAL_NOT_FOUND");
    }

    [Fact]
    public async Task Withdrawal_bank_account_returns_full_iban_to_operator()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var save = await seller.Client.PutAsJsonAsync("/api/v1/me/bank-account", new { holderName = "Wallet Seller", iban = IbanRajhi4 });
        save.StatusCode.Should().Be(HttpStatusCode.OK, await save.Content.ReadAsStringAsync());
        var request = await Post(seller.Client, "/api/v1/me/wallet/withdrawals", new { amount = 100m, idempotencyKey = Key() });
        var withdrawalId = (await Data(request)).GetProperty("id").GetInt64();

        // (a) An operator with the view permission gets the full IBAN —
        // the one the manual transfer must go to — plus holder and bank.
        var operatorUser = await AdminTestKit.CreateAsync(factory, "admin.withdrawals.view");
        var got = await operatorUser.Client.GetAsync($"/api/v1/admin/withdrawals/{withdrawalId}/bank-account");
        got.StatusCode.Should().Be(HttpStatusCode.OK, await got.Content.ReadAsStringAsync());
        var data = await Data(got);
        data.GetProperty("withdrawalId").GetInt64().Should().Be(withdrawalId);
        data.GetProperty("iban").GetString().Should().Be(IbanRajhi4);
        data.GetProperty("holderName").GetString().Should().Be("Wallet Seller");
        data.GetProperty("bankName").GetString().Should().BeOneOf("مصرف الراجحي", "Al Rajhi Bank");
        // The snapshot taken at request time travels along, so the operator
        // can compare it with the account as it stands now.
        data.GetProperty("ibanMasked").GetString().Should().EndWith("7599");

        // (b) A caller without the view permission is refused — an app user,
        // and an operator who holds approve but not view.
        var stranger = await NewUser();
        var denied = await stranger.Client.GetAsync($"/api/v1/admin/withdrawals/{withdrawalId}/bank-account");
        denied.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(denied)).Should().Be("ADMIN_FORBIDDEN");

        var noView = await AdminTestKit.CreateAsync(factory, "admin.withdrawals.approve");
        var denied2 = await noView.Client.GetAsync($"/api/v1/admin/withdrawals/{withdrawalId}/bank-account");
        denied2.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(denied2)).Should().Be("ADMIN_FORBIDDEN");

        // (c) A nonexistent withdrawal id returns not-found.
        var missing = await operatorUser.Client.GetAsync("/api/v1/admin/withdrawals/999999999/bank-account");
        missing.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(missing)).Should().Be("WALLET_WITHDRAWAL_NOT_FOUND");
    }

    [Fact]
    public async Task Deal_funded_from_wallet_balance()
    {
        // The buyer needs wallet money first: he sells a 1000 SAR deal and
        // it is released, so his wallet holds 950 (1000 - 50 fee).
        var funder = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, funder);
        (await Post(funder.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var before = await Data(await funder.Client.GetAsync("/api/v1/me/wallet"));
        before.GetProperty("availableBalance").GetDecimal().Should().Be(950m);

        // Now he buys a 500 SAR deal from someone else and funds it from
        // the wallet: no gateway, no bank account anywhere in the path.
        var seller = await NewUser();
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = funder.Phone, description = "iPhone in good condition",
            amount = 500m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var dealId = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        (await Post(funder.Client, $"/api/v1/deals/{dealId}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var done = await Data(fund);
        // Same full detail the accept endpoint returns — not just dealId/status/amount.
        done.GetProperty("id").GetInt64().Should().Be(dealId);
        done.GetProperty("title").GetString().Should().Be("Used phone");
        done.GetProperty("status").GetString().Should().Be("funded");
        done.GetProperty("amount").GetDecimal().Should().Be(500m);

        var deal = await Data(await funder.Client.GetAsync($"/api/v1/deals/{dealId}"));
        deal.GetProperty("status").GetString().Should().Be("funded");

        var after = await Data(await funder.Client.GetAsync("/api/v1/me/wallet"));
        after.GetProperty("availableBalance").GetDecimal().Should().Be(450m);
        after.GetProperty("escrowHeld").GetDecimal().Should().Be(500m);

        // Funding twice is refused: the deal is already funded.
        var again = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null, Key());
        ErrorCode(await Json(again)).Should().Be("DEAL_INVALID_STATE");
    }

    [Fact]
    public async Task Deal_funded_from_wallet_without_accept()
    {
        // Paying accepts the deal: no separate accept call is needed.
        var funder = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, funder);
        (await Post(funder.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = funder.Phone, description = "iPhone in good condition",
            amount = 500m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var dealId = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        var fund = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var done = await Data(fund);
        // Same full detail the accept endpoint returns — not just dealId/status/amount.
        done.GetProperty("id").GetInt64().Should().Be(dealId);
        done.GetProperty("title").GetString().Should().Be("Used phone");
        done.GetProperty("status").GetString().Should().Be("funded");
        done.GetProperty("amount").GetDecimal().Should().Be(500m);

        var deal = await Data(await funder.Client.GetAsync($"/api/v1/deals/{dealId}"));
        deal.GetProperty("status").GetString().Should().Be("funded");
        deal.GetProperty("acceptedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
        deal.GetProperty("paymentMethod").GetString().Should().Be("wallet");

        var after = await Data(await funder.Client.GetAsync("/api/v1/me/wallet"));
        after.GetProperty("availableBalance").GetDecimal().Should().Be(450m);
        after.GetProperty("escrowHeld").GetDecimal().Should().Be(500m);
    }

    [Fact]
    public async Task Deal_fund_from_wallet_insufficient_balance()
    {
        // Same 950 SAR wallet as above, but the deal costs more than it holds.
        var funder = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, funder);
        (await Post(funder.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = funder.Phone, description = "iPhone in good condition",
            amount = 1000m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var dealId = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        (await Post(funder.Client, $"/api/v1/deals/{dealId}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null, Key());
        ErrorCode(await Json(fund)).Should().Be("WALLET_INSUFFICIENT_BALANCE");

        // The operation stopped: the deal is still waiting for funding and
        // the wallet is untouched.
        var deal = await Data(await funder.Client.GetAsync($"/api/v1/deals/{dealId}"));
        deal.GetProperty("status").GetString().Should().Be("awaiting_funding");
        var wallet = await Data(await funder.Client.GetAsync("/api/v1/me/wallet"));
        wallet.GetProperty("availableBalance").GetDecimal().Should().Be(950m);
    }

    [Fact]
    public async Task Deal_funded_from_wallet_without_idempotency_key()
    {
        // Same 950 SAR wallet as above, but the caller sends no
        // X-Idempotency-Key header at all: the server generates one key
        // per deal, so the call funds normally and a header-less retry
        // returns the same answer instead of charging twice.
        var funder = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, funder);
        (await Post(funder.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = funder.Phone, description = "iPhone in good condition",
            amount = 500m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var dealId = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        (await Post(funder.Client, $"/api/v1/deals/{dealId}/accept", new { acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null);
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var done = await Data(fund);
        done.GetProperty("status").GetString().Should().Be("funded");
        done.GetProperty("amount").GetDecimal().Should().Be(500m);

        // A header-less retry returns the same answer, and the wallet was
        // charged exactly once.
        var again = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null);
        again.StatusCode.Should().Be(HttpStatusCode.OK, await again.Content.ReadAsStringAsync());
        var replayed = await Data(again);
        replayed.GetProperty("status").GetString().Should().Be("funded");
        replayed.GetProperty("amount").GetDecimal().Should().Be(500m);

        var after = await Data(await funder.Client.GetAsync("/api/v1/me/wallet"));
        after.GetProperty("availableBalance").GetDecimal().Should().Be(450m);
        after.GetProperty("escrowHeld").GetDecimal().Should().Be(500m);
    }

    [Fact]
    public async Task Withdrawal_with_inline_bank_account_saves_it_and_withdraws()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        // No bank account saved yet: the account rides along with the withdrawal.
        var request = await Post(seller.Client, "/api/v1/me/wallet/withdrawals",
            new { amount = 400m, bankAccount = new { holderName = "Wallet Seller", iban = IbanRajhi5 } });
        request.StatusCode.Should().Be(HttpStatusCode.Created, await request.Content.ReadAsStringAsync());
        var created = await Data(request);
        created.GetProperty("status").GetString().Should().Be("pending");
        created.GetProperty("ibanSnapshotMasked").GetString().Should().EndWith("7510");

        // And the account is now the saved one.
        var account = await Data(await seller.Client.GetAsync("/api/v1/me/bank-account"));
        account.GetProperty("holderName").GetString().Should().Be("Wallet Seller");
        account.GetProperty("ibanMasked").GetString().Should().EndWith("7510");
    }

    [Fact]
    public async Task Withdrawal_with_inline_bank_account_replaces_saved_account()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);
        var save = await seller.Client.PutAsJsonAsync("/api/v1/me/bank-account", new { holderName = "Wallet Seller", iban = IbanRajhi6 });
        save.StatusCode.Should().Be(HttpStatusCode.OK, await save.Content.ReadAsStringAsync());

        var request = await Post(seller.Client, "/api/v1/me/wallet/withdrawals",
            new { amount = 100m, idempotencyKey = Key(), bankAccount = new { holderName = "Wallet Seller 2", iban = IbanRajhi7 } });
        request.StatusCode.Should().Be(HttpStatusCode.Created, await request.Content.ReadAsStringAsync());
        (await Data(request)).GetProperty("ibanSnapshotMasked").GetString().Should().EndWith("7512");

        var account = await Data(await seller.Client.GetAsync("/api/v1/me/bank-account"));
        account.GetProperty("holderName").GetString().Should().Be("Wallet Seller 2");
        account.GetProperty("ibanMasked").GetString().Should().EndWith("7512");
    }

    [Fact]
    public async Task Withdrawal_with_invalid_inline_bank_account_is_rejected()
    {
        var buyer = await NewUser();
        var seller = await NewUser();
        await ReleasedDeal(buyer, seller);
        (await Post(seller.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var request = await Post(seller.Client, "/api/v1/me/wallet/withdrawals",
            new { amount = 100m, idempotencyKey = Key(), bankAccount = new { holderName = "Wallet Seller", iban = "SA00INVALID" } });
        request.StatusCode.Should().Be(HttpStatusCode.OK);
        ErrorCode(await Json(request)).Should().Be("INVALID_IBAN");

        // Nothing was saved and no withdrawal was created.
        var list = await Json(await seller.Client.GetAsync("/api/v1/me/wallet/withdrawals"));
        list.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(0);
        (await Data(await seller.Client.GetAsync("/api/v1/me/bank-account"))).ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Deal_fund_from_wallet_records_wallet_payment_method()
    {
        // The buyer accepted with apple_pay, but the money came from the wallet:
        // the method shown is the one that actually paid.
        var funder = await NewUser();
        var firstBuyer = await NewUser();
        await ReleasedDeal(firstBuyer, funder);
        (await Post(funder.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var seller = await NewUser();
        var create = await Post(seller.Client, "/api/v1/deals", new
        {
            title = "Used phone", buyerPhoneOrCode = funder.Phone, description = "iPhone in good condition",
            amount = 500m, durationValue = 24, durationUnit = "hour", needShipping = false
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var dealId = (await Json(create)).GetProperty("data").GetProperty("id").GetInt64();

        (await Post(funder.Client, $"/api/v1/deals/{dealId}/accept", new { paymentMethod = "apple_pay" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var fund = await Post(funder.Client, $"/api/v1/deals/{dealId}/fund-from-wallet", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());

        var deal = await Data(await funder.Client.GetAsync($"/api/v1/deals/{dealId}"));
        deal.GetProperty("status").GetString().Should().Be("funded");
        deal.GetProperty("paymentMethod").GetString().Should().Be("wallet");
    }
}
