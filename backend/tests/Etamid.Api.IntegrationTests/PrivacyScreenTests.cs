using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Etamid.Api.IntegrationTests;

/// <summary>GET /api/v1/me/privacy: the whole Privacy &amp; Security screen in one call — a flat list of rows.</summary>
public class PrivacyScreenTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private static int _counter = 700;

    private readonly HttpClient _anon = factory.CreateClient();

    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private sealed record Account(HttpClient Client, string Phone, string Email);

    private async Task<Account> SignedIn()
    {
        var n = Interlocked.Increment(ref _counter);
        var phone = $"05079{n:D5}";
        var email = $"priv.{n}@example.com";

        await _anon.PostAsJsonAsync("/api/v1/auth/register/individual",
            new { username = "User " + n, phone, email, password = Password, acceptTerms = true });
        var verify = await _anon.PostAsJsonAsync("/api/v1/auth/otp/verify", new { phone, code = factory.Emails.CodeFor(email) });
        var token = (await Json(verify)).GetProperty("data").GetProperty("accessToken").GetString()!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return new Account(client, phone, email);
    }

    private async Task<HttpClient> SecondLogin(Account a)
    {
        var login = await _anon.PostAsJsonAsync("/api/v1/auth/login", new { phone = a.Phone, password = Password });
        var token = (await Json(login)).GetProperty("data").GetProperty("accessToken").GetString()!;

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static async Task<JsonElement> GetPrivacy(HttpClient client, string? language = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me/privacy");
        if (language is not null) request.Headers.Add("Accept-Language", language);
        return await Json(await client.SendAsync(request));
    }

    [Fact]
    public async Task Returns_flat_list_with_permissions_and_verification_sessions()
    {
        var a = await SignedIn();

        var body = await GetPrivacy(a.Client);

        body.GetProperty("success").GetBoolean().Should().BeTrue();

        var data = body.GetProperty("data");
        data.GetArrayLength().Should().Be(4);
        data[0].GetProperty("code").GetString().Should().Be("location");
        data[1].GetProperty("code").GetString().Should().Be("photos");
        data[2].GetProperty("code").GetString().Should().Be("files");
        data[3].GetProperty("code").GetString().Should().Be("verification-sessions");
        data[0].GetProperty("title").GetString().Should().Be("Location Access");
        data[0].GetProperty("description").GetString().Should().StartWith("The app requests access to your location");
        data[3].GetProperty("title").GetString().Should().Be("Verification and Sessions");

        // Permission rows carry no sessions key; only the verification row does.
        data[0].TryGetProperty("sessions", out _).Should().BeFalse();
        data[3].TryGetProperty("sessions", out _).Should().BeTrue();

        var sessions = data[3].GetProperty("sessions");
        sessions.GetArrayLength().Should().Be(1);
        sessions[0].GetProperty("isCurrent").GetBoolean().Should().BeTrue();
        Guid.TryParse(sessions[0].GetProperty("sessionId").GetString(), out _).Should().BeTrue();
        sessions[0].GetProperty("lastActiveAt").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Returns_Arabic_text_with_Accept_Language_ar()
    {
        var a = await SignedIn();

        var data = (await GetPrivacy(a.Client, "ar")).GetProperty("data");

        data[0].GetProperty("title").GetString()
            .Should().Be("استخدام الموقع الجغرافي");
        data[0].GetProperty("description").GetString()
            .Should().StartWith("يطلب التطبيق الوصول إلى موقعك الجغرافي");
        data[3].GetProperty("title").GetString()
            .Should().Be("التحقق والجلسات");
    }

    [Fact]
    public async Task Two_logins_show_two_sessions_with_only_the_latest_current()
    {
        var a = await SignedIn();
        var second = await SecondLogin(a);

        var data = (await GetPrivacy(second)).GetProperty("data");

        var sessions = data[3].GetProperty("sessions");
        sessions.GetArrayLength().Should().Be(2);
        sessions.EnumerateArray().Count(s => s.GetProperty("isCurrent").GetBoolean()).Should().Be(1);

        // The flat list is the same 4 rows whatever the session.
        data.GetArrayLength().Should().Be(4);
    }

    [Fact]
    public async Task Logout_all_empties_sessions_but_keeps_permissions()
    {
        var a = await SignedIn();
        await SecondLogin(a);

        var logout = await a.Client.PostAsync("/api/v1/auth/logout-all", null);
        logout.StatusCode.Should().Be(HttpStatusCode.OK);

        var data = (await GetPrivacy(a.Client)).GetProperty("data");

        data[3].GetProperty("sessions").GetArrayLength().Should().Be(0);
        data.GetArrayLength().Should().Be(4);
    }

    [Fact]
    public async Task Without_a_token_the_screen_is_refused()
    {
        var body = await GetPrivacy(_anon);

        body.GetProperty("success").GetBoolean().Should().BeFalse();
    }
}
