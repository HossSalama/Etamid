using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Etamid.Api.IntegrationTests;

/// <summary>GET /api/v1/me/privacy: the whole Privacy &amp; Security screen in one call.</summary>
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
    public async Task Returns_permissions_and_sessions_in_one_call()
    {
        var a = await SignedIn();

        var body = await GetPrivacy(a.Client);

        body.GetProperty("success").GetBoolean().Should().BeTrue();

        var permissions = body.GetProperty("data").GetProperty("permissions");
        permissions.GetArrayLength().Should().Be(3);
        permissions[0].GetProperty("code").GetString().Should().Be("location");
        permissions[1].GetProperty("code").GetString().Should().Be("photos");
        permissions[2].GetProperty("code").GetString().Should().Be("files");
        permissions[0].GetProperty("title").GetString().Should().Be("Location Access");
        permissions[0].GetProperty("description").GetString().Should().StartWith("The app requests access to your location");

        var sessions = body.GetProperty("data").GetProperty("sessions");
        sessions.GetArrayLength().Should().Be(1);
        sessions[0].GetProperty("isCurrent").GetBoolean().Should().BeTrue();
        Guid.TryParse(sessions[0].GetProperty("sessionId").GetString(), out _).Should().BeTrue();
        sessions[0].GetProperty("lastActiveAt").GetString().Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Returns_Arabic_text_with_Accept_Language_ar()
    {
        var a = await SignedIn();

        var body = await GetPrivacy(a.Client, "ar");

        body.GetProperty("data").GetProperty("permissions")[0].GetProperty("title").GetString()
            .Should().Be("استخدام الموقع الجغرافي");
        body.GetProperty("data").GetProperty("permissions")[0].GetProperty("description").GetString()
            .Should().StartWith("يطلب التطبيق الوصول إلى موقعك الجغرافي");
    }

    [Fact]
    public async Task Two_logins_show_two_sessions_with_only_the_latest_current()
    {
        var a = await SignedIn();
        var second = await SecondLogin(a);

        var body = await GetPrivacy(second);

        var sessions = body.GetProperty("data").GetProperty("sessions");
        sessions.GetArrayLength().Should().Be(2);
        sessions.EnumerateArray().Count(s => s.GetProperty("isCurrent").GetBoolean()).Should().Be(1);

        // Permissions are the same static list whatever the session.
        body.GetProperty("data").GetProperty("permissions").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task Logout_all_empties_sessions_but_keeps_permissions()
    {
        var a = await SignedIn();
        await SecondLogin(a);

        var logout = await a.Client.PostAsync("/api/v1/auth/logout-all", null);
        logout.StatusCode.Should().Be(HttpStatusCode.OK);

        var body = await GetPrivacy(a.Client);

        body.GetProperty("data").GetProperty("sessions").GetArrayLength().Should().Be(0);
        body.GetProperty("data").GetProperty("permissions").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task Without_a_token_the_screen_is_refused()
    {
        var body = await GetPrivacy(_anon);

        body.GetProperty("success").GetBoolean().Should().BeFalse();
    }
}
