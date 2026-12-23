using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Etamid.Application.Common.Interfaces;
using Etamid.Application.CompanyDeals;
using Etamid.Domain.Config;
using Etamid.Domain.Notifications;
using Etamid.Infrastructure.Payments;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Etamid.Api.IntegrationTests;

/// <summary>
/// Company deals (design cycle): create sends immediately (Pending +
/// counterparty notified), counterparty acceptance, per-installment escrow
/// (fund, approve, release), reject-and-resubmit, automatic penalties 30
/// days past the due date, and
/// operator waiver. Funding goes through the Fake gateway + signed webhook,
/// like the individual-deal tests; no bank accounts are saved here, so no
/// IBAN is shared with any other test class.
/// </summary>
public class CompanyDealTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private static int _counter = 9500;

    private readonly HttpClient _anon = factory.CreateClient();

    private sealed record Party(HttpClient Client, string Phone);

    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<JsonElement> Data(HttpResponseMessage r) => (await Json(r)).GetProperty("data");

    private async Task<Party> NewUser()
    {
        var n = Interlocked.Increment(ref _counter);
        var local = $"05095{n:D5}";
        var email = $"company.{n}@example.com";

        var registration = await _anon.PostAsJsonAsync("/api/v1/auth/register/individual",
            new { username = "Company User " + n, phone = local, email, password = Password, acceptTerms = true });
        registration.StatusCode.Should().Be(HttpStatusCode.Created, await registration.Content.ReadAsStringAsync());
        var code = factory.Emails.CodeFor(email);
        var verify = await _anon.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone = local, code });
        verify.StatusCode.Should().Be(HttpStatusCode.OK, await verify.Content.ReadAsStringAsync());
        var token = (await Json(verify)).GetProperty("data").GetProperty("accessToken").GetString()!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Party(client, local);
    }

    private async Task<Party> NewCompany()
    {
        var n = Interlocked.Increment(ref _counter);
        var local = $"05095{n:D5}";
        var email = $"company.{n}@example.com";

        var registration = await _anon.PostAsJsonAsync("/api/v1/auth/register/company",
            new { companyName = "Test Company " + n, ownerPhone = local, commercialRegNo = $"10{n:D7}", email, password = Password, acceptTerms = true });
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

    private async Task<long> CreateDeal(Party creator, Party counterparty, decimal total, params (string? Label, decimal Amount, string Due)[] installments)
        => await CreateDealWithOptions(creator, counterparty, total, null, installments);

    private async Task<long> CreateDealWithOptions(
        Party creator, Party counterparty, decimal total, decimal? penaltyPercent,
        params (string? Label, decimal Amount, string Due)[] installments)
    {
        var create = await creator.Client.PostAsJsonAsync("/api/v1/company-deals", new
        {
            counterpartyPhoneOrCode = counterparty.Phone,
            title = "Supply agreement",
            details = "Monthly supply of packaging",
            totalAmount = total,
            startDate = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd"),
            approvalSendDaysBefore = 7,
            approvalResponseDays = 3,
            penaltyPercent = penaltyPercent,
            installments = installments.Select(i => new { label = i.Label, amount = i.Amount, dueDate = i.Due }).ToList()
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        return (await Data(create)).GetProperty("id").GetInt64();
    }

    private async Task AcceptDeal(Party creator, Party counterparty, long dealId)
    {
        var accept = await Post(counterparty.Client, $"/api/v1/company-deals/{dealId}/accept", new { acceptTerms = true });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
    }

    private async Task<long> InstallmentIdOf(Party viewer, long dealId, int index)
    {
        var detail = await viewer.Client.GetAsync($"/api/v1/company-deals/{dealId}");
        detail.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await Data(detail)).GetProperty("installments")[index].GetProperty("id").GetInt64();
    }

    private async Task FundViaWebhook(Party payer, long dealId, long installmentId, decimal amount)
    {
        var fund = await Post(payer.Client, $"/api/v1/company-deals/{dealId}/installments/{installmentId}/fund", null, Key());
        fund.StatusCode.Should().Be(HttpStatusCode.OK, await fund.Content.ReadAsStringAsync());
        var data = await Data(fund);
        data.GetProperty("dealStatus").GetString().Should().Be("active");
        var providerPaymentId = data.GetProperty("providerPaymentId").GetString()!;
        var body = JsonSerializer.Serialize(new { eventId = "evt_" + Key(), type = "payment.succeeded", providerPaymentId, amount, currency = "SAR" });
        var webhook = new HttpRequestMessage(HttpMethod.Post, "/api/v1/payments/webhook")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        webhook.Headers.Add("X-Signature", HmacWebhookSignatureVerifier.Sign(EtamidFactory.WebhookSecret, body));
        (await _anon.SendAsync(webhook)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private async Task<long> UserIdOf(string phone)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        return await db.Users.AsNoTracking().Where(u => u.Phone == phone).Select(u => u.Id).FirstAsync();
    }

    private async Task<int> NotificationCount(long userId, NotificationType type, long companyDealId)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
        return await db.Notifications.AsNoTracking()
            .CountAsync(n => n.UserId == userId && n.Type == type && n.CompanyDealId == companyDealId);
    }

    private async Task<CompanyMaintenanceDto> RunMaintenance()
    {
        using var scope = factory.Services.CreateScope();
        var sender = scope.ServiceProvider.GetRequiredService<ISender>();
        var result = await sender.Send(new RunCompanyInstallmentMaintenanceCommand());
        result.IsSuccess.Should().BeTrue(result.Error.Code);
        return result.Value;
    }

    private static string Due(int daysFromNow)
        => DateOnly.FromDateTime(DateTime.UtcNow.AddDays(daysFromNow)).ToString("yyyy-MM-dd");

    [Fact]
    public async Task Create_pending_validates_installment_sum()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();

        var bad = await creator.Client.PostAsJsonAsync("/api/v1/company-deals", new
        {
            counterpartyPhoneOrCode = counterparty.Phone,
            title = "Supply agreement",
            details = "Monthly supply",
            totalAmount = 1500m,
            startDate = Due(0),
            installments = new[] { new { label = "First", amount = 1000m, dueDate = Due(30) } }
        });
        bad.StatusCode.Should().Be(HttpStatusCode.OK, await bad.Content.ReadAsStringAsync());
        (await Json(bad)).GetProperty("errors")[0].GetProperty("code").GetString()
            .Should().Be("COMPANY_INSTALLMENTS_SUM_MISMATCH");

        var id = await CreateDeal(creator, counterparty, 1500m,
            ("First", 1000m, Due(30)), ("Second", 500m, Due(60)));
        var detail = await creator.Client.GetAsync($"/api/v1/company-deals/{id}");
        var data = await Data(detail);
        data.GetProperty("status").GetString().Should().Be("pending");
        data.GetProperty("submittedAt").ValueKind.Should().NotBe(JsonValueKind.Null);
        data.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
        data.GetProperty("availableActions").EnumerateArray().Select(a => a.GetString())
            .Should().BeEquivalentTo(["cancel"]);
        data.GetProperty("totalAmount").GetDecimal().Should().Be(1500m);
        data.GetProperty("installments").GetArrayLength().Should().Be(2);
    }

    [Fact]
    public async Task Create_stores_typed_counterparty_name_and_phone()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();

        // The design's step 1 has a free-text company-name field: the typed
        // name is the deal's display name, not the registered name.
        var create = await creator.Client.PostAsJsonAsync("/api/v1/company-deals", new
        {
            counterpartyPhoneOrCode = counterparty.Phone,
            counterpartyName = "شركة المستقبل للتقنية",
            title = "Supply agreement",
            details = "Monthly supply",
            totalAmount = 1000m,
            startDate = Due(0),
            installments = new[] { new { label = "Only", amount = 1000m, dueDate = Due(30) } }
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var id = (await Data(create)).GetProperty("id").GetInt64();
        var data = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        data.GetProperty("counterpartyName").GetString().Should().Be("شركة المستقبل للتقنية");
        data.GetProperty("counterpartyPhone").GetString().Should().Be(counterparty.Phone);
    }

    [Fact]
    public async Task Lookup_company_only_rejects_individual()
    {
        var company = await NewCompany();
        var otherCompany = await NewCompany();
        var individual = await NewUser();

        // With companyOnly, an individual is not a match at all: the list
        // comes back empty instead of an error.
        var rejected = await company.Client.GetAsync(
            $"/api/v1/users/lookup?q={Uri.EscapeDataString(individual.Phone)}&companyOnly=true");
        rejected.StatusCode.Should().Be(HttpStatusCode.OK, await rejected.Content.ReadAsStringAsync());
        (await Data(rejected)).GetArrayLength().Should().Be(0);

        // ...but the same individual still resolves without the flag, so the
        // individual-deal seller preview keeps working unchanged.
        var plain = await company.Client.GetAsync($"/api/v1/users/lookup?q={Uri.EscapeDataString(individual.Phone)}");
        plain.StatusCode.Should().Be(HttpStatusCode.OK, await plain.Content.ReadAsStringAsync());
        (await Data(plain))[0].GetProperty("sellerId").GetInt64().Should().BeGreaterThan(0);
        var ok = await company.Client.GetAsync(
               $"/api/v1/users/lookup?q={Uri.EscapeDataString(otherCompany.Phone)}&companyOnly=true");
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        (await Data(ok))[0].GetProperty("name").GetString().Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task Create_notifies_counterparty_and_accept_notifies_creator()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));

        var counterpartyId = await UserIdOf(counterparty.Phone);
        (await NotificationCount(counterpartyId, NotificationType.DealRequest, id)).Should().Be(1);

        (await Post(counterparty.Client, $"/api/v1/company-deals/{id}/accept", new { acceptTerms = true }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var creatorId = await UserIdOf(creator.Phone);
        (await NotificationCount(creatorId, NotificationType.DealAccepted, id)).Should().Be(1);
    }

    [Fact]
    public async Task Maintenance_auto_requests_approval_when_send_day_arrives()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // Due in 5 days, send 7 days before: the send-day (2 days ago)
        // already passed, so the first maintenance run must send it.
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(5)));
        await AcceptDeal(creator, counterparty, id);

        await RunMaintenance();
        var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        var row = detail.GetProperty("installments")[0];
        row.GetProperty("status").GetString().Should().Be("awaiting_approval");
        row.GetProperty("approvalDeadlineAt").ValueKind.Should().NotBe(JsonValueKind.Null);

        var counterpartyId = await UserIdOf(counterparty.Phone);
        (await NotificationCount(counterpartyId, NotificationType.PaymentApproval, id)).Should().Be(1);

        // Idempotent: a second run must not re-request.
        await RunMaintenance();
        detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("awaiting_approval");
        (await NotificationCount(counterpartyId, NotificationType.PaymentApproval, id)).Should().Be(1);
    }

    [Fact]
    public async Task Maintenance_deadline_expiry_applies_penalty_and_keeps_request_open()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDealWithOptions(creator, counterparty, 1000m, 10m, ("Only", 1000m, Due(30)));
        await AcceptDeal(creator, counterparty, id);
        var installment = await InstallmentIdOf(creator, id, 0);
        (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{installment}/request-approval"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // The counterparty never answers: past the 3-day response deadline
        // the penalty applies (10% of the TOTAL 1000 = 100), but the request
        // stays open so a late approval is still possible.
        factory.Clock.Advance(TimeSpan.FromDays(4));
        try
        {
            var maintenance = await RunMaintenance();
            maintenance.PenaltiesAppliedCount.Should().Be(1);

            var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("awaiting_approval");
            var penalties = detail.GetProperty("penalties");
            penalties.GetArrayLength().Should().Be(1);
            penalties[0].GetProperty("baseAmount").GetDecimal().Should().Be(1000m);
            penalties[0].GetProperty("penaltyAmount").GetDecimal().Should().Be(100m);
            penalties[0].GetProperty("status").GetString().Should().Be("applied");

            // Idempotent: a second run must not charge twice.
            maintenance = await RunMaintenance();
            maintenance.PenaltiesAppliedCount.Should().Be(0);
            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("penalties").GetArrayLength().Should().Be(1);
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Individual_cannot_create_company_deal()
    {
        var creator = await NewUser();
        var counterparty = await NewUser();

        var create = await creator.Client.PostAsJsonAsync("/api/v1/company-deals", new
        {
            counterpartyPhoneOrCode = counterparty.Phone,
            title = "Supply agreement",
            details = "Monthly supply",
            totalAmount = 1000m,
            startDate = Due(0),
            installments = new[] { new { label = "Only", amount = 1000m, dueDate = Due(30) } }
        });
        create.StatusCode.Should().Be(HttpStatusCode.OK, await create.Content.ReadAsStringAsync());
        (await Json(create)).GetProperty("errors")[0].GetProperty("code").GetString()
            .Should().Be("COMPANY_DEAL_CREATOR_MUST_BE_COMPANY");
    }

    [Fact]
    public async Task Individual_cannot_be_the_counterparty_of_a_company_deal()
    {
        var creator = await NewCompany();
        var counterparty = await NewUser();

        var create = await creator.Client.PostAsJsonAsync("/api/v1/company-deals", new
        {
            counterpartyPhoneOrCode = counterparty.Phone,
            title = "Supply agreement",
            details = "Monthly supply",
            totalAmount = 1000m,
            startDate = Due(0),
            installments = new[] { new { label = "Only", amount = 1000m, dueDate = Due(30) } }
        });
        create.StatusCode.Should().Be(HttpStatusCode.OK, await create.Content.ReadAsStringAsync());
        (await Json(create)).GetProperty("errors")[0].GetProperty("code").GetString()
            .Should().Be("COMPANY_DEAL_COUNTERPARTY_MUST_BE_COMPANY");
    }

    [Fact]
    public async Task Create_is_pending_and_counterparty_accepts()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));

        var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("status").GetString().Should().Be("pending");

        // The creator cannot accept their own deal (wrong role: FORBIDDEN, not NOT_FOUND).
        var ownAccept = await Post(creator.Client, $"/api/v1/company-deals/{id}/accept", new { acceptTerms = true });
        ownAccept.StatusCode.Should().Be(HttpStatusCode.OK);

        var accept = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/accept", new { acceptTerms = true });
        accept.StatusCode.Should().Be(HttpStatusCode.OK, await accept.Content.ReadAsStringAsync());
        (await Data(accept)).GetProperty("status").GetString().Should().Be("active");
    }

    [Fact]
    public async Task Counterparty_reject_with_reason()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));

        // Reason 13 is a company_reject_reason seed; reason 1 is a deal
        // reject_reason, so it must not validate here.
        var badReason = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/reject", new { reasonId = 1 });
        badReason.StatusCode.Should().Be(HttpStatusCode.OK, await badReason.Content.ReadAsStringAsync());

        var reject = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/reject",
            new { reasonId = 13, note = "Schedule does not work" });
        reject.StatusCode.Should().Be(HttpStatusCode.OK, await reject.Content.ReadAsStringAsync());
        (await Data(reject)).GetProperty("status").GetString().Should().Be("rejected");
    }

    [Fact]
    public async Task Installment_approve_and_escrow_release()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // The creator's wallet must be active before its balance is visible.
        (await Post(creator.Client, "/api/v1/me/wallet/activate")).StatusCode.Should().Be(HttpStatusCode.OK);

        var id = await CreateDeal(creator, counterparty, 1500m,
            ("First", 1000m, Due(30)), ("Second", 500m, Due(60)));
        await AcceptDeal(creator, counterparty, id);

        var first = await InstallmentIdOf(creator, id, 0);
        await FundViaWebhook(counterparty, id, first, 1000m);
        (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{first}/request-approval"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var approve = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/installments/{first}/approve");
        approve.StatusCode.Should().Be(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());

        // First release carries the single per-deal platform fee (50).
        var wallet = await Data(await creator.Client.GetAsync("/api/v1/me/wallet"));
        wallet.GetProperty("availableBalance").GetDecimal().Should().Be(950m);
        var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("paid");
        detail.GetProperty("status").GetString().Should().Be("active");

        // Second release takes no further fee, and paying it completes the deal.
        var second = await InstallmentIdOf(creator, id, 1);
        await FundViaWebhook(counterparty, id, second, 500m);
        (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{second}/request-approval"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await Post(counterparty.Client, $"/api/v1/company-deals/{id}/installments/{second}/approve"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        wallet = await Data(await creator.Client.GetAsync("/api/v1/me/wallet"));
        wallet.GetProperty("availableBalance").GetDecimal().Should().Be(1450m);
        detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("status").GetString().Should().Be("completed");
    }

    [Fact]
    public async Task Installment_reject_and_resubmit()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));
        await AcceptDeal(creator, counterparty, id);
        var installment = await InstallmentIdOf(creator, id, 0);

        (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{installment}/request-approval"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var reject = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/installments/{installment}/reject",
            new { reason = "Work incomplete" });
        reject.StatusCode.Should().Be(HttpStatusCode.OK, await reject.Content.ReadAsStringAsync());
        var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        var row = detail.GetProperty("installments")[0];
        row.GetProperty("status").GetString().Should().Be("upcoming");
        row.GetProperty("rejectionReason").GetString().Should().Be("Work incomplete");
        detail.GetProperty("status").GetString().Should().Be("active");

        // Resubmission after revision: the deal and its schedule survive.
        (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{installment}/request-approval"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var approve = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/installments/{installment}/approve");
        approve.StatusCode.Should().Be(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());
        detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
    }

    [Fact]
    public async Task Installment_reject_reasons_lookup_and_reject_by_reason_id()
    {
        var lookup = await _anon.GetAsync("/api/v1/lookups/installment-reject-reasons");
        lookup.StatusCode.Should().Be(HttpStatusCode.OK, await lookup.Content.ReadAsStringAsync());
        var reasons = await Data(lookup);
        reasons.GetArrayLength().Should().Be(5);
        reasons.EnumerateArray().Select(r => r.GetProperty("code").GetString())
            .Should().Equal("work_not_completed", "quality_mismatch", "delivery_delayed",
                "incomplete_documents", "other");
        var reasonId = reasons[0].GetProperty("id").GetInt64();

        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));
        await AcceptDeal(creator, counterparty, id);
        var installment = await InstallmentIdOf(creator, id, 0);
        (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{installment}/request-approval"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Neither reason nor reasonId is a validation error, and a
        // company_reject_reason id (13) does not validate here.
        var empty = await Post(counterparty.Client,
            $"/api/v1/company-deals/{id}/installments/{installment}/reject", new { });
        (await Json(empty)).GetProperty("success").GetBoolean().Should().BeFalse();
        var badReason = await Post(counterparty.Client,
            $"/api/v1/company-deals/{id}/installments/{installment}/reject", new { reasonId = 13 });
        (await Json(badReason)).GetProperty("errors")[0].GetProperty("code").GetString()
            .Should().Be("INVALID_VALUE");

        var reject = await Post(counterparty.Client,
            $"/api/v1/company-deals/{id}/installments/{installment}/reject",
            new { reasonId, note = "Missing the final report" });
        reject.StatusCode.Should().Be(HttpStatusCode.OK, await reject.Content.ReadAsStringAsync());
        var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("installments")[0].GetProperty("rejectionReason").GetString()
            .Should().Contain("Missing the final report");
    }

    [Fact]
    public async Task Maintenance_auto_requests_approval_with_default_send_day_when_unset()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // No approvalSendDaysBefore at all: the default is 7 days before
        // the due date, and this installment is due in 5, so the first
        // maintenance run must send the request on its own.
        var create = await creator.Client.PostAsJsonAsync("/api/v1/company-deals", new
        {
            counterpartyPhoneOrCode = counterparty.Phone,
            title = "Supply agreement",
            details = "Monthly supply",
            totalAmount = 1000m,
            startDate = Due(0),
            installments = new[] { new { label = "Only", amount = 1000m, dueDate = Due(5) } }
        });
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync());
        var id = (await Data(create)).GetProperty("id").GetInt64();
        (await Data(create)).GetProperty("approvalSendDaysBefore").ValueKind.Should().Be(JsonValueKind.Null);
        await AcceptDeal(creator, counterparty, id);

        await RunMaintenance();
        var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
        detail.GetProperty("installments")[0].GetProperty("status").GetString()
            .Should().Be("awaiting_approval");
        var counterpartyId = await UserIdOf(counterparty.Phone);
        (await NotificationCount(counterpartyId, NotificationType.PaymentApproval, id)).Should().Be(1);
    }

    [Fact]
    public async Task Overdue_installment_can_be_requested_for_approval()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDealWithOptions(creator, counterparty, 1000m, null, ("Only", 1000m, Due(0)));
        await AcceptDeal(creator, counterparty, id);
        var installment = await InstallmentIdOf(creator, id, 0);

        // Nobody asked for approval in time: the maintenance run flips the
        // installment to overdue. Before this fix there was no way back —
        // request-approval only accepted scheduled or rejected.
        factory.Clock.Advance(TimeSpan.FromDays(2));
        try
        {
            await RunMaintenance();
            var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            var row = detail.GetProperty("installments")[0];
            row.GetProperty("status").GetString().Should().Be("upcoming");
            row.GetProperty("availableActions").EnumerateArray().Select(a => a.GetString())
                .Should().Contain("request_approval");
            detail.GetProperty("availableActions").EnumerateArray().Select(a => a.GetString())
                .Should().Contain("request_approval");

            // The creator asks late; the counterparty can still approve.
            (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{installment}/request-approval"))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            row = detail.GetProperty("installments")[0];
            row.GetProperty("status").GetString().Should().Be("awaiting_approval");
            row.GetProperty("approvalDeadlineAt").ValueKind.Should().NotBe(JsonValueKind.Null);

            // The next maintenance run must not undo the open request.
            await RunMaintenance();
            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("awaiting_approval");

            var approve = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/installments/{installment}/approve");
            approve.StatusCode.Should().Be(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());
            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Penalty_applied_installment_can_be_requested_for_approval()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDealWithOptions(creator, counterparty, 1000m, 10m, ("Only", 1000m, Due(0)));
        await AcceptDeal(creator, counterparty, id);
        var installment = await InstallmentIdOf(creator, id, 0);

        // 30+ days past due the penalty applies (10% of the total 1000)
        // and the installment becomes penalty_applied — still approvable.
        factory.Clock.Advance(TimeSpan.FromDays(32)); // fixed 30-day grace
        try
        {
            var maintenance = await RunMaintenance();
            maintenance.PenaltiesAppliedCount.Should().Be(1);

            var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            var row = detail.GetProperty("installments")[0];
            row.GetProperty("status").GetString().Should().Be("upcoming");
            row.GetProperty("penaltyAmount").GetDecimal().Should().Be(100m);

            (await Post(creator.Client, $"/api/v1/company-deals/{id}/installments/{installment}/request-approval"))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("awaiting_approval");

            var approve = await Post(counterparty.Client, $"/api/v1/company-deals/{id}/installments/{installment}/approve");
            approve.StatusCode.Should().Be(HttpStatusCode.OK, await approve.Content.ReadAsStringAsync());
            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Penalty_applied_after_fixed_30_days()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDealWithOptions(creator, counterparty, 1000m, 10m, ("Only", 1000m, Due(0)));
        await AcceptDeal(creator, counterparty, id);

        factory.Clock.Advance(TimeSpan.FromDays(32)); // fixed 30-day grace
        try
        {
            var maintenance = await RunMaintenance();
            maintenance.PenaltiesAppliedCount.Should().Be(1);

            var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
            var penalties = detail.GetProperty("penalties");
            penalties.GetArrayLength().Should().Be(1);
            penalties[0].GetProperty("penaltyAmount").GetDecimal().Should().Be(100m);
            penalties[0].GetProperty("status").GetString().Should().Be("applied");
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Penalty_uses_total_amount_as_base_not_installment()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // Design sample: total 2,450,000 in 4 installments of 612,500 at 5%.
        // The penalty is 5% of the TOTAL = 122,500 — NOT 5% of the late
        // installment (30,625). A single-installment deal cannot tell the two
        // apart, so this test needs four installments to prove the base.
        var id = await CreateDealWithOptions(creator, counterparty, 2450000m, 5m,
            ("First", 612500m, Due(0)),
            ("Second", 612500m, Due(30)),
            ("Third", 612500m, Due(60)),
            ("Fourth", 612500m, Due(90)));
        await AcceptDeal(creator, counterparty, id);

        factory.Clock.Advance(TimeSpan.FromDays(32)); // fixed 30-day grace
        try
        {
            var maintenance = await RunMaintenance();
            maintenance.PenaltiesAppliedCount.Should().Be(1);

            var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
            var penalties = detail.GetProperty("penalties");
            penalties.GetArrayLength().Should().Be(1);
            penalties[0].GetProperty("baseAmount").GetDecimal().Should().Be(2450000m);
            penalties[0].GetProperty("penaltyAmount").GetDecimal().Should().Be(122500m);
            penalties[0].GetProperty("status").GetString().Should().Be("applied");
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Operator_waives_penalty()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDealWithOptions(creator, counterparty, 1000m, 10m, ("Only", 1000m, Due(0)));
        await AcceptDeal(creator, counterparty, id);

        factory.Clock.Advance(TimeSpan.FromDays(32)); // fixed 30-day grace
        try
        {
            await RunMaintenance();
            var detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            var penaltyId = detail.GetProperty("penalties")[0].GetProperty("id").GetInt64();

            // Waiver needs the admin permission, like wallet approvals.
            var denied = await Post(creator.Client, $"/api/v1/admin/company-deals/penalties/{penaltyId}/waive",
                new { reason = "Goodwill" });
            denied.StatusCode.Should().Be(HttpStatusCode.OK);

            factory.Clock.Reset();
            var waiver = await AdminTestKit.CreateAsync(factory, "admin.penalties.waive");
            var waived = await Post(waiver.Client, $"/api/v1/admin/company-deals/penalties/{penaltyId}/waive",
                new { reason = "Goodwill gesture" });
            waived.StatusCode.Should().Be(HttpStatusCode.OK, await waived.Content.ReadAsStringAsync());
            (await Data(waived)).GetProperty("status").GetString().Should().Be("waived");

            detail = await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}"));
            detail.GetProperty("installments")[0].GetProperty("status").GetString().Should().Be("upcoming");
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task Non_participant_cannot_see_deal()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var stranger = await NewUser();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));

        var seen = await Json(await stranger.Client.GetAsync($"/api/v1/company-deals/{id}"));
        seen.GetProperty("success").GetBoolean().Should().BeFalse();
        var accept = await Post(stranger.Client, $"/api/v1/company-deals/{id}/accept", new { acceptTerms = true });
        (await Json(accept)).GetProperty("success").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task List_new_tab_is_pending_for_buyer_only_and_role_filters()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // Create sends immediately: both deals are Pending. The "new" tab
        // is buyer-only, so the seller who sent them does not see them
        // there; the counterparty waiting to answer does.
        _ = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));
        var pendingId = await CreateDeal(creator, counterparty, 2000m, ("Only", 2000m, Due(30)));

        var creatorList = await creator.Client.GetAsync("/api/v1/company-deals?tab=new");
        creatorList.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Data(creatorList)).GetArrayLength().Should().Be(0);

        var counterpartyList = await counterparty.Client.GetAsync("/api/v1/company-deals?tab=new");
        counterpartyList.StatusCode.Should().Be(HttpStatusCode.OK);
        var items = await Data(counterpartyList);
        items.GetArrayLength().Should().Be(2);
        items[0].GetProperty("id").GetInt64().Should().Be(pendingId);
        items[0].GetProperty("status").GetString().Should().Be("pending");
        items[0].GetProperty("role").GetString().Should().Be("buyer");

        // An explicit status filter is unchanged: the seller still finds
        // his sent pending deals that way.
        var creatorPending = await Data(await creator.Client.GetAsync("/api/v1/company-deals?status=pending"));
        creatorPending.GetArrayLength().Should().Be(2);

        // Role filter: seller = deals I created, buyer = deals sent to me.
        var creatorAsSeller = await Data(await creator.Client.GetAsync("/api/v1/company-deals?role=seller"));
        creatorAsSeller.GetArrayLength().Should().Be(2);
        creatorAsSeller[0].GetProperty("role").GetString().Should().Be("seller");
        (await Data(await creator.Client.GetAsync("/api/v1/company-deals?role=buyer")))
            .GetArrayLength().Should().Be(0);
        (await Data(await counterparty.Client.GetAsync("/api/v1/company-deals?role=buyer")))
            .GetArrayLength().Should().Be(2);
        (await Data(await counterparty.Client.GetAsync("/api/v1/company-deals?role=seller")))
            .GetArrayLength().Should().Be(0);

        // Invalid role is a validation error, like the other filters.
        var badRole = await Json(await creator.Client.GetAsync("/api/v1/company-deals?role=operator"));
        badRole.GetProperty("success").GetBoolean().Should().BeFalse();
        badRole.GetProperty("errors")[0].GetProperty("code").GetString().Should().Be("INVALID_VALUE");

        // After acceptance the deal leaves "new" and shows in "active"
        // for both sides.
        await AcceptDeal(creator, counterparty, pendingId);
        (await Data(await creator.Client.GetAsync("/api/v1/company-deals?tab=active")))
            .GetArrayLength().Should().Be(1);
        (await Data(await counterparty.Client.GetAsync("/api/v1/company-deals?tab=active")))
            .GetArrayLength().Should().Be(1);
        (await Data(await counterparty.Client.GetAsync("/api/v1/company-deals?tab=new")))
            .GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Detail_visible_to_counterparty_from_create()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        var id = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));

        (await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}")))
            .GetProperty("status").GetString().Should().Be("pending");
        var counterpartyView = await Data(await counterparty.Client.GetAsync($"/api/v1/company-deals/{id}"));
        counterpartyView.GetProperty("status").GetString().Should().Be("pending");
        counterpartyView.GetProperty("availableActions").EnumerateArray().Select(a => a.GetString())
            .Should().BeEquivalentTo(["accept", "reject"]);
    }

    [Fact]
    public async Task Home_counts_both_roles_and_needs_attention()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // A Pending deal waiting on the counterparty, and an Active deal.
        _ = await CreateDeal(creator, counterparty, 1000m, ("Only", 1000m, Due(30)));
        var activeId = await CreateDeal(creator, counterparty, 2000m,
            ("First", 1200m, Due(30)), ("Second", 800m, Due(60)));
        await AcceptDeal(creator, counterparty, activeId);
        var creatorName = (await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{activeId}")))
            .GetProperty("creatorName").GetString();

        // Creator home: owed the two unpaid installments; the Pending deal
        // she sent does not count under "new" (buyer-only) and waits on
        // the counterparty, not her.
        var creatorHome = await Data(await creator.Client.GetAsync("/api/v1/company-deals/home"));
        creatorHome.GetProperty("totalEntitlements").GetDecimal().Should().Be(2000m);
        creatorHome.GetProperty("activeDealsCount").GetInt32().Should().Be(1);
        creatorHome.GetProperty("upcomingInstallments").GetArrayLength().Should().Be(2);
        creatorHome.GetProperty("upcomingInstallments")[0].GetProperty("amount").GetDecimal().Should().Be(1200m);
        creatorHome.GetProperty("tabNewCount").GetInt32().Should().Be(0);
        creatorHome.GetProperty("tabActiveCount").GetInt32().Should().Be(1);
        creatorHome.GetProperty("tabCompletedCount").GetInt32().Should().Be(0);
        creatorHome.GetProperty("needsAttentionCount").GetInt32().Should().Be(0);

        // Counterparty home: same Active deal, entitlements 0, upcoming rows
        // show the CREATOR's name, and the Pending deal needs her answer.
        var counterpartyHome = await Data(await counterparty.Client.GetAsync("/api/v1/company-deals/home"));
        counterpartyHome.GetProperty("totalEntitlements").GetDecimal().Should().Be(0m);
        counterpartyHome.GetProperty("activeDealsCount").GetInt32().Should().Be(1);
        counterpartyHome.GetProperty("upcomingInstallments").GetArrayLength().Should().Be(2);
        counterpartyHome.GetProperty("upcomingInstallments")[0].GetProperty("counterpartyName").GetString()
            .Should().Be(creatorName);
        counterpartyHome.GetProperty("tabNewCount").GetInt32().Should().Be(1);
        counterpartyHome.GetProperty("tabActiveCount").GetInt32().Should().Be(1);
        counterpartyHome.GetProperty("tabCompletedCount").GetInt32().Should().Be(0);
        counterpartyHome.GetProperty("needsAttentionCount").GetInt32().Should().Be(1);

        // One more Pending deal: only the counterparty's "new" and
        // attention counts rise; the seller's "new" count stays 0.
        _ = await CreateDeal(creator, counterparty, 3000m, ("Only", 3000m, Due(30)));
        counterpartyHome = await Data(await counterparty.Client.GetAsync("/api/v1/company-deals/home"));
        counterpartyHome.GetProperty("tabNewCount").GetInt32().Should().Be(2);
        counterpartyHome.GetProperty("needsAttentionCount").GetInt32().Should().Be(2);
        creatorHome = await Data(await creator.Client.GetAsync("/api/v1/company-deals/home"));
        creatorHome.GetProperty("tabNewCount").GetInt32().Should().Be(0);
        creatorHome.GetProperty("needsAttentionCount").GetInt32().Should().Be(0);
    }

    [Fact]
    public async Task Upcoming_installments_view_all_pages_past_home_top_10()
    {
        var creator = await NewCompany();
        var counterparty = await NewCompany();
        // 12 unpaid installments on one Active deal: home shows 10,
        // view-all pages through all 12 soonest first.
        var installments = Enumerable.Range(1, 12)
            .Select(n => ((string?)$"I{n}", 100m, Due(n * 10))).ToArray();
        var id = await CreateDeal(creator, counterparty, 1200m, installments);
        await AcceptDeal(creator, counterparty, id);

        var home = await Data(await creator.Client.GetAsync("/api/v1/company-deals/home"));
        home.GetProperty("upcomingInstallments").GetArrayLength().Should().Be(10);

        var page1 = await Json(await creator.Client.GetAsync(
            "/api/v1/company-deals/upcoming-installments?page=1&pageSize=5"));
        page1.GetProperty("data").GetArrayLength().Should().Be(5);
        page1.GetProperty("data")[0].GetProperty("label").GetString().Should().Be("I1");
        page1.GetProperty("data")[0].GetProperty("amount").GetDecimal().Should().Be(100m);
        page1.GetProperty("data")[0].GetProperty("bucket").GetString().Should().Be("on_time");
        page1.GetProperty("meta").GetProperty("page").GetInt32().Should().Be(1);
        page1.GetProperty("meta").GetProperty("pageSize").GetInt32().Should().Be(5);
        page1.GetProperty("meta").GetProperty("total").GetInt32().Should().Be(12);
        page1.GetProperty("meta").GetProperty("totalPages").GetInt32().Should().Be(3);

        var page3 = await Json(await creator.Client.GetAsync(
            "/api/v1/company-deals/upcoming-installments?page=3&pageSize=5"));
        page3.GetProperty("data").GetArrayLength().Should().Be(2);
        page3.GetProperty("data")[1].GetProperty("label").GetString().Should().Be("I12");

        // pageSize clamps to 50 like the company list; default page is 1.
        var clamped = await Json(await counterparty.Client.GetAsync(
            "/api/v1/company-deals/upcoming-installments?pageSize=100"));
        clamped.GetProperty("data").GetArrayLength().Should().Be(12);
        clamped.GetProperty("meta").GetProperty("page").GetInt32().Should().Be(1);
        clamped.GetProperty("meta").GetProperty("pageSize").GetInt32().Should().Be(50);
        // Counterparty rows show the creator's name, same as home.
        var creatorName = (await Data(await creator.Client.GetAsync($"/api/v1/company-deals/{id}")))
            .GetProperty("creatorName").GetString();
        clamped.GetProperty("data")[0].GetProperty("counterpartyName").GetString()
            .Should().Be(creatorName);
    }
}
