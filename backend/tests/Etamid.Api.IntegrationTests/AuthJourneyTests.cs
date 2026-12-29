using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Etamid.Api.IntegrationTests;

public class AuthJourneyTests(EtamidFactory factory) : IClassFixture<EtamidFactory>
{
    private const string Password = "Pass#123";
    private readonly HttpClient _client = factory.CreateClient();

    private static async Task<JsonElement> Json(HttpResponseMessage r)
        => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static string Code(JsonElement body) => body.GetProperty("errors")[0].GetProperty("code").GetString()!;

    private Task<HttpResponseMessage> Post(string url, object? body, string? bearer = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        if (bearer is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return _client.SendAsync(req);
    }

    private Task<HttpResponseMessage> Register(string local, string email)
        => Post("/api/v1/auth/register/individual",
            new { username = "Ahmed", phone = local, email, password = Password, acceptTerms = true });

    private Task<HttpResponseMessage> VerifyEmail(string local, string code)
        => Post("/api/v1/auth/otp/verify", new { phone = local, code });

    /// <summary>Registers and activates an account with the emailed code.</summary>
    private async Task<JsonElement> RegisterAndVerify(string local, string email)
    {
        (await Register(local, email)).StatusCode.Should().Be(HttpStatusCode.Created);
        var verify = await VerifyEmail(local, factory.Emails.CodeFor(email));
        verify.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await Json(verify)).GetProperty("data");
    }

    private static string WrongCode(string real) => real == "000000" ? "111111" : "000000";

    [Fact]
    public async Task Full_journey_register_verify_email_me_refresh_and_reuse_detection()
    {
        var reg = await Register("0501110001", "a1@example.com");
        reg.StatusCode.Should().Be(HttpStatusCode.Created);
        var regData = (await Json(reg)).GetProperty("data");
        regData.GetProperty("verificationMethod").GetString().Should().Be("email");
        regData.GetProperty("verificationRequired").GetBoolean().Should().BeTrue();

        // Not activated yet
        var early = await Post("/api/v1/auth/login", new { phone = "0501110001", password = Password });
        early.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(early)).Should().Be("ACCOUNT_NOT_VERIFIED");
        (await Json(early)).GetProperty("data").GetProperty("needVerify").GetBoolean().Should().BeTrue();

        var real = factory.Emails.CodeFor("a1@example.com");
        var wrong = await VerifyEmail("0501110001", WrongCode(real));
        wrong.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(wrong)).Should().Be("OTP_INVALID");

        var verify = await VerifyEmail("0501110001", real);
        verify.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await Json(verify)).GetProperty("data");
        var access = data.GetProperty("accessToken").GetString()!;
        var refresh = data.GetProperty("refreshToken").GetString()!;
        data.GetProperty("user").GetProperty("emailVerified").GetBoolean().Should().BeTrue();

        var meReq = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        meReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        (await _client.SendAsync(meReq)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await Post("/api/v1/auth/refresh", new { refreshToken = refresh })).StatusCode.Should().Be(HttpStatusCode.OK);

        var reused = await Post("/api/v1/auth/refresh", new { refreshToken = refresh });
        reused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Code(await Json(reused)).Should().Be("REFRESH_REUSED");

        (await Post("/api/v1/auth/login", new { phone = "0501110001", password = Password })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Reused_refresh_token_returns_401()
    {
        var data = await RegisterAndVerify("0501110003", "reuse401@example.com");
        var refresh = data.GetProperty("refreshToken").GetString()!;

        (await Post("/api/v1/auth/refresh", new { refreshToken = refresh })).StatusCode.Should().Be(HttpStatusCode.OK);

        var reused = await Post("/api/v1/auth/refresh", new { refreshToken = refresh });
        reused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Code(await Json(reused)).Should().Be("REFRESH_REUSED");
    }

    [Fact]
    public async Task Expired_access_token_returns_401()
    {
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ExpiredAccessToken());
        var res = await _client.SendAsync(req);
        res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Code(await Json(res)).Should().Be("TOKEN_EXPIRED");
    }

    [Fact]
    public async Task Expired_refresh_token_returns_401()
    {
        var data = await RegisterAndVerify("0501110016", "expired-refresh@example.com");
        var refresh = data.GetProperty("refreshToken").GetString()!;

        // Move past the 30-day refresh-token lifetime, then restore the clock.
        factory.Clock.Advance(TimeSpan.FromDays(31));
        try
        {
            var res = await Post("/api/v1/auth/refresh", new { refreshToken = refresh });
            res.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            Code(await Json(res)).Should().Be("TOKEN_INVALID");
        }
        finally
        {
            factory.Clock.Advance(TimeSpan.FromDays(-31));
        }
    }

    /// <summary>Hand-built expired JWT: same secret the factory sets
    /// (EtamidFactory), issuer/audience from the Jwt defaults.</summary>
    private static string ExpiredAccessToken()
    {
        const string secret = "integration-tests-secret-0123456789-abcdef";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var header = Base64Url("{\"alg\":\"HS256\",\"typ\":\"JWT\"}");
        var payload = Base64Url(JsonSerializer.Serialize(new
        {
            iss = "etamid",
            aud = "etamid-clients",
            sub = "1",
            exp = now - 300,
            nbf = now - 600,
            iat = now - 600
        }));
        var data = $"{header}.{payload}";
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(secret));
        var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(data)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{data}.{signature}";
    }

    private static string Base64Url(string text)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private Task<HttpResponseMessage> Put(string url, object? body, string bearer)
    {
        var req = new HttpRequestMessage(HttpMethod.Put, url);
        if (body is not null) req.Content = JsonContent.Create(body);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        return _client.SendAsync(req);
    }

    [Fact]
    public async Task Login_returns_needVerify_until_the_new_email_is_verified()
    {
        await RegisterAndVerify("0501110019", "nv1@example.com");

        var first = await Post("/api/v1/auth/login", new { phone = "0501110019", password = Password });
        first.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstData = (await Json(first)).GetProperty("data");
        firstData.GetProperty("needVerify").GetBoolean().Should().BeFalse();
        var access = firstData.GetProperty("accessToken").GetString()!;

        // The registration OTP was issued seconds ago; move past the 60s
        // resend cooldown so the changed email's code is actually sent.
        factory.Clock.Advance(TimeSpan.FromSeconds(61));

        var put = await Put("/api/v1/me", new { email = "nv1.new@example.com" }, access);
        (await Json(put)).GetProperty("data").GetProperty("emailChanged").GetBoolean().Should().BeTrue();

        var second = await Post("/api/v1/auth/login", new { phone = "0501110019", password = Password });
        second.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(second)).GetProperty("data").GetProperty("needVerify").GetBoolean().Should().BeTrue();

        var verify = await VerifyEmail("0501110019", factory.Emails.CodeFor("nv1.new@example.com"));
        verify.StatusCode.Should().Be(HttpStatusCode.OK);

        var third = await Post("/api/v1/auth/login", new { phone = "0501110019", password = Password });
        third.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(third)).GetProperty("data").GetProperty("needVerify").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task A_code_works_once()
    {
        await Register("0501110008", "h1@example.com");
        var code = factory.Emails.CodeFor("h1@example.com");

        (await VerifyEmail("0501110008", code)).StatusCode.Should().Be(HttpStatusCode.OK);
        var again = await VerifyEmail("0501110008", code);
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(again)).Should().Be("ACCOUNT_ALREADY_VERIFIED");
    }

    [Fact]
    public async Task Duplicate_verified_phone_is_rejected()
    {
        await RegisterAndVerify("0501110002", "b1@example.com");

        var dup = await Register("0501110002", "b2@example.com");
        dup.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(dup)).Should().Be("PHONE_EXISTS");
    }

    [Fact]
    public async Task Changing_email_before_resend_cooldown_is_rejected_and_original_code_remains_valid()
    {
        (await Register("0501110007", "g1@example.com")).StatusCode.Should().Be(HttpStatusCode.Created);
        var retry = await Register("0501110007", "g2@example.com");
        retry.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(retry)).Should().Be("OTP_COOLDOWN");

        var verify = await VerifyEmail("0501110007", factory.Emails.CodeFor("g1@example.com"));
        verify.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Resending_during_cooldown_sends_a_fresh_code()
    {
        await Register("0501110009", "i1@example.com");
        var before = factory.Emails.SentCount;

        var resend = await Post("/api/v1/auth/otp/resend", new { phone = "0501110009" });
        resend.StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Emails.SentCount.Should().Be(before + 1);

        var fresh = factory.Emails.CodeFor("i1@example.com");
        (await VerifyEmail("0501110009", fresh)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Resend_for_an_unknown_phone_looks_like_success()
    {
        var before = factory.Emails.SentCount;
        (await Post("/api/v1/auth/otp/resend", new { phone = "0501119999" })).StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Emails.SentCount.Should().Be(before);
    }

    [Fact]
    public async Task Five_wrong_codes_kill_the_code_even_for_the_right_one()
    {
        await Register("0501110010", "j1@example.com");
        var real = factory.Emails.CodeFor("j1@example.com");

        for (var i = 0; i < 5; i++)
            (await VerifyEmail("0501110010", WrongCode(real))).StatusCode.Should().Be(HttpStatusCode.OK);

        var locked = await VerifyEmail("0501110010", real);
        locked.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(locked)).Should().Be("OTP_ATTEMPTS_EXCEEDED");
    }

    [Fact]
    public async Task Malformed_code_is_rejected()
    {
        await Register("0501110011", "k1@example.com");
        var r = await VerifyEmail("0501110011", "12ab");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(r)).Should().Be("OTP_INVALID");
    }

    [Fact]
    public async Task Weak_password_is_rejected_with_a_field()
    {
        var r = await Post("/api/v1/auth/register/individual",
            new { username = "A", phone = "0501110004", email = "d@example.com", password = "abcdef", acceptTerms = true });
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        var err = (await Json(r)).GetProperty("errors")[0];
        err.GetProperty("code").GetString().Should().Be("WEAK_PASSWORD");
        err.GetProperty("field").GetString().Should().Be("password");
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account()
    {
        await RegisterAndVerify("0501110005", "e1@example.com");

        for (var i = 0; i < 5; i++)
            await Post("/api/v1/auth/login", new { phone = "0501110005", password = "Wrong#999" });

        var locked = await Post("/api/v1/auth/login", new { phone = "0501110005", password = Password });
        locked.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(locked)).Should().Be("ACCOUNT_LOCKED");
        locked.Headers.Contains("Retry-After").Should().BeTrue();
    }

    [Fact]
    public async Task Forgot_password_three_steps_then_login_with_the_new_password()
    {
        await RegisterAndVerify("0501110006", "f1@example.com");

        (await Post("/api/v1/auth/password/forgot", new { phone = "0501110006" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var code = factory.Emails.CodeFor("f1@example.com");

        var wrong = await Post("/api/v1/auth/password/verify-otp", new { phone = "0501110006", code = WrongCode(code) });
        wrong.StatusCode.Should().Be(HttpStatusCode.OK);

        var verified = await Post("/api/v1/auth/password/verify-otp", new { phone = "0501110006", code });
        verified.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = (await Json(verified)).GetProperty("data");
        var resetToken = data.GetProperty("resetToken").GetString();
        resetToken.Should().NotBeNullOrWhiteSpace();
        data.GetProperty("expiresInSeconds").GetInt32().Should().Be(600);

        // Knowing the phone alone must not reset the password (report 1.1):
        // no token and a wrong token both fail while the session is open.
        var noToken = await Post("/api/v1/auth/password/reset",
            new { phone = "0501110006", newPassword = "New#4567", confirmPassword = "New#4567" });
        Code(await Json(noToken)).Should().Be("REQUIRED");
        var wrongToken = await Post("/api/v1/auth/password/reset",
            new { phone = "0501110006", resetToken = "wrong-token", newPassword = "New#4567", confirmPassword = "New#4567" });
        Code(await Json(wrongToken)).Should().Be("RESET_TOKEN_INVALID");

        var reset = await Post("/api/v1/auth/password/reset",
            new { phone = "0501110006", resetToken, newPassword = "New#4567", confirmPassword = "New#4567" });
        reset.StatusCode.Should().Be(HttpStatusCode.OK);

        (await Post("/api/v1/auth/login", new { phone = "0501110006", password = "New#4567" })).StatusCode.Should().Be(HttpStatusCode.OK);

        // The old password is now wrong — and the error says so specifically.
        var oldPassword = await Post("/api/v1/auth/login", new { phone = "0501110006", password = Password });
        oldPassword.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(oldPassword)).Should().Be("WRONG_PASSWORD");

        // The reset session is single-use.
        var again = await Post("/api/v1/auth/password/reset",
            new { phone = "0501110006", resetToken, newPassword = "Other#4567", confirmPassword = "Other#4567" });
        again.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(again)).Should().Be("RESET_TOKEN_INVALID");
    }

    [Fact]
    public async Task Resend_code_is_accepted_at_password_verify_otp()
    {
        await RegisterAndVerify("0501110014", "pw1@example.com");

        // The resend code (Registration purpose) verifies the password flow too.
        (await Post("/api/v1/auth/otp/resend", new { phone = "0501110014" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var code = factory.Emails.CodeFor("pw1@example.com");

        var verified = await Post("/api/v1/auth/password/verify-otp", new { phone = "0501110014", code });
        verified.StatusCode.Should().Be(HttpStatusCode.OK);
        var resetToken = (await Json(verified)).GetProperty("data").GetProperty("resetToken").GetString();
        resetToken.Should().NotBeNullOrWhiteSpace();

        var reset = await Post("/api/v1/auth/password/reset",
            new { phone = "0501110014", resetToken, newPassword = "New#4567", confirmPassword = "New#4567" });
        reset.StatusCode.Should().Be(HttpStatusCode.OK);

        (await Post("/api/v1/auth/login", new { phone = "0501110014", password = "New#4567" })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Forgot_password_never_reveals_whether_the_phone_exists()
    {
        var before = factory.Emails.SentCount;
        var r = await Post("/api/v1/auth/password/forgot", new { phone = "0501118888" });
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        factory.Emails.SentCount.Should().Be(before);
    }

    [Fact]
    public async Task Reset_without_a_verified_code_is_rejected()
    {
        var r = await Post("/api/v1/auth/password/reset",
            new { phone = "0501110015", resetToken = "never-issued", newPassword = "New#4567", confirmPassword = "New#4567" });
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(r)).Should().Be("RESET_TOKEN_INVALID");
    }

    /// <summary>
    /// Login failures name the actual problem: an unregistered phone, a
    /// wrong password, and a malformed phone each get their own code
    /// (owner decision 2026-11-09 — phone registration is probeable).
    /// </summary>
    [Fact]
    public async Task Login_errors_are_specific_to_the_failure()
    {
        var unknown = await Post("/api/v1/auth/login", new { phone = "0501110012", password = Password });
        unknown.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(unknown)).Should().Be("PHONE_NOT_REGISTERED");

        await RegisterAndVerify("0501110013", "m1@example.com");
        var wrongPassword = await Post("/api/v1/auth/login", new { phone = "0501110013", password = "Wrong#999" });
        wrongPassword.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(wrongPassword)).Should().Be("WRONG_PASSWORD");

        var malformed = await Post("/api/v1/auth/login", new { phone = "123", password = Password });
        malformed.StatusCode.Should().Be(HttpStatusCode.OK);
        Code(await Json(malformed)).Should().Be("INVALID_PHONE");
    }

    /// <summary>
    /// The outer message carries the same detail as errors[] (owner decision
    /// 2026-11-15): mobile clients display message directly, so a validation
    /// failure names the actual problem instead of "Validation failed.".
    /// </summary>
    [Fact]
    public async Task Validation_failures_put_the_detail_in_the_outer_message()
    {
        var malformed = await Post("/api/v1/auth/login", new { phone = "123", password = Password });
        malformed.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await Json(malformed);
        Code(body).Should().Be("INVALID_PHONE");
        body.GetProperty("message").GetString().Should().Be("Enter a valid Saudi mobile number (05XXXXXXXX).");

        var twoBad = await Post("/api/v1/auth/register/individual",
            new { username = "testuser", phone = "123", email = "t2@example.com", password = "weak", acceptTerms = true });
        twoBad.StatusCode.Should().Be(HttpStatusCode.OK);
        var outer = (await Json(twoBad)).GetProperty("message").GetString()!;
        outer.Should().Contain("Enter a valid Saudi mobile number (05XXXXXXXX).");
        outer.Should().Contain("Password must be 6-64 characters, with no spaces and at least one symbol such as #.");
    }

    [Fact]
    public async Task Me_without_token_is_401_with_the_envelope()
    {
        var r = await _client.GetAsync("/api/v1/me");
        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        Code(await Json(r)).Should().Be("UNAUTHORIZED");
    }
}
