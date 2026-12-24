using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Atlas.Modules.Identity.Features.Auth;
using Atlas.Modules.Identity.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public class AuthTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_verify_sign_in_and_sign_out_end_to_end()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var email = TestUsers.NewEmail();

        var register = await client.PostAsync("/api/v1/auth/register", new { email, password = TestUsers.Password, displayName = "Meera Iyer", acceptTerms = true });
        register.StatusCode.Should().Be(HttpStatusCode.Accepted);

        // Not confirmed yet: the correct password is refused with a clear reason.
        var early = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false });
        early.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await early.ErrorCodeAsync()).Should().Be("auth.email_not_verified");

        var mail = await factory.Mail.WaitForAsync(email, "Confirm your email");
        mail.Text.Should().Contain("Hello Meera Iyer").And.Contain("http://localhost:5173/verify-email#user=");
        var (userId, token) = mail.LinkParameters();
        (await client.PostAsync("/api/v1/auth/verify-email", new { userId, token })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var signIn = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = true });
        signIn.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await signIn.Content.ReadFromJsonAsync<JsonElement>(Ct);
        me.GetProperty("id").GetGuid().Should().Be(userId);
        me.GetProperty("profile").GetProperty("displayName").GetString().Should().Be("Meera Iyer");
        me.GetProperty("profile").GetProperty("visibility").GetString().Should().Be("private");
        me.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).Should().Equal("User");

        (await client.GetJsonAsync("/api/v1/auth/session")).GetProperty("authenticated").GetBoolean().Should().BeTrue();

        (await client.PostAsync("/api/v1/auth/sign-out")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetJsonAsync("/api/v1/auth/session")).GetProperty("authenticated").GetBoolean().Should().BeFalse();
        (await client.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // The account agreed to the current terms and privacy notice. (A stale appsettings value once pinned an old version.)
        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        var versions = await identity.Consents.Where(c => c.UserId == userId).Select(c => c.Version).ToListAsync(Ct);
        versions.Should().HaveCount(2).And.AllBe(new ConsentOptions().CurrentVersion);
    }

    [Fact]
    public async Task Session_cookie_is_HttpOnly_SameSite_Lax_and_not_readable_by_scripts()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory);
        var client = await TestUsers.AnonymousAsync(factory);
        var response = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = true });

        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("atlas_session=", StringComparison.Ordinal)).ToLowerInvariant();
        cookie.Should().Contain("httponly").And.Contain("samesite=lax").And.Contain("path=/").And.Contain("expires=");
    }

    [Fact]
    public async Task Outside_development_the_session_cookie_is_Secure_with_the_Host_prefix()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory);
        using var staging = factory.WithWebHostBuilder(b => b.UseEnvironment("Staging").UseSetting("Audit:IpHashKey", "staging-test-key"));
        var client = new ApiClient(staging.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") }));
        await client.RefreshCsrfAsync();

        var response = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var cookie = response.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("__Host-atlas_session=", StringComparison.Ordinal)).ToLowerInvariant();
        cookie.Should().Contain("secure").And.Contain("httponly").And.Contain("samesite=lax");
    }

    [Fact]
    public async Task Registering_an_existing_email_answers_the_same_and_tells_the_owner()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory);
        var newcomer = await TestUsers.AnonymousAsync(factory);
        var fresh = TestUsers.NewEmail();

        var forExisting = await newcomer.PostAsync("/api/v1/auth/register", new { email, password = "another long secret", displayName = "Someone", acceptTerms = true });
        var forNew = await newcomer.PostAsync("/api/v1/auth/register", new { email = fresh, password = "another long secret", displayName = "Someone", acceptTerms = true });

        forExisting.StatusCode.Should().Be(HttpStatusCode.Accepted);
        forNew.StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await forExisting.Content.ReadAsStringAsync(Ct)).Should().Be(await forNew.Content.ReadAsStringAsync(Ct));
        (await factory.Mail.WaitForAsync(email, "Someone tried to sign up")).Text.Should().Contain("you already have one");
    }

    [Fact]
    public async Task Weak_passwords_are_refused_the_same_way_for_new_and_existing_addresses()
    {
        var (_, existing, _) = await TestUsers.SignedInAsync(factory);
        var client = await TestUsers.AnonymousAsync(factory);
        foreach (var email in new[] { existing, TestUsers.NewEmail() })
        {
            foreach (var weak in new[] { "short", "1234567890", "aaaaaaaaaaaa" })
            {
                var response = await client.PostAsync("/api/v1/auth/register", new { email, password = weak, displayName = "X", acceptTerms = true });
                response.StatusCode.Should().Be(HttpStatusCode.BadRequest, $"'{weak}' must be refused");
                var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
                problem.GetProperty("errors").TryGetProperty("password", out _).Should().BeTrue();
            }
        }
    }

    [Fact]
    public async Task Registration_requires_agreeing_to_the_terms()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var response = await client.PostAsync("/api/v1/auth/register", new { email = TestUsers.NewEmail(), password = TestUsers.Password, displayName = "X", acceptTerms = false });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("acceptTerms", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Unknown_email_and_wrong_password_give_identical_answers()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory);
        var client = await TestUsers.AnonymousAsync(factory);

        var unknown = await client.PostAsync("/api/v1/auth/sign-in", new { email = TestUsers.NewEmail(), password = "wrong password here", rememberMe = false });
        var wrong = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = "wrong password here", rememberMe = false });

        unknown.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        wrong.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var a = await unknown.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var b = await wrong.Content.ReadFromJsonAsync<JsonElement>(Ct);
        a.GetProperty("errorCode").GetString().Should().Be("auth.invalid_credentials").And.Be(b.GetProperty("errorCode").GetString());
        a.GetProperty("detail").GetString().Should().Be(b.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_even_against_the_right_one()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory);
        var client = await TestUsers.AnonymousAsync(factory);

        for (var i = 0; i < 4; i++)
        {
            (await client.PostAsync("/api/v1/auth/sign-in", new { email, password = $"wrong guess {i}", rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        var fifth = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = "wrong guess 5", rememberMe = false });
        (await fifth.ErrorCodeAsync()).Should().Be("auth.locked_out");

        var right = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false });
        right.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await right.ErrorCodeAsync()).Should().Be("auth.locked_out");
    }

    [Fact]
    public async Task Password_reset_works_once_lifts_lockout_and_notifies()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory);
        var client = await TestUsers.AnonymousAsync(factory);
        for (var i = 0; i < 5; i++)
        {
            await client.PostAsync("/api/v1/auth/sign-in", new { email, password = $"wrong {i}", rememberMe = false });
        }

        (await client.PostAsync("/api/v1/auth/forgot-password", new { email })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var (userId, token) = (await factory.Mail.WaitForAsync(email, "Reset your Atlas password")).LinkParameters();

        const string newPassword = "a brand new passphrase";
        (await client.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // The same link cannot be used twice.
        var again = await client.PostAsync("/api/v1/auth/reset-password", new { userId, token, newPassword = "yet another passphrase" });
        again.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await again.ErrorCodeAsync()).Should().Be("auth.invalid_link");

        (await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsync("/api/v1/auth/sign-in", new { email, password = newPassword, rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        await factory.Mail.WaitForAsync(email, "password was changed");
    }

    [Fact]
    public async Task Forgot_password_answers_the_same_for_unknown_addresses_and_sends_nothing()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var nobody = TestUsers.NewEmail("nobody");
        var response = await client.PostAsync("/api/v1/auth/forgot-password", new { email = nobody });
        response.StatusCode.Should().Be(HttpStatusCode.Accepted);
        await Task.Delay(1500, Ct);
        (await factory.Mail.CountAsync(nobody)).Should().Be(0);
    }

    [Fact]
    public async Task A_tampered_verification_link_is_refused()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var email = TestUsers.NewEmail();
        await client.PostAsync("/api/v1/auth/register", new { email, password = TestUsers.Password, displayName = "X", acceptTerms = true });
        var (userId, _) = (await factory.Mail.WaitForAsync(email, "Confirm your email")).LinkParameters();

        var response = await client.PostAsync("/api/v1/auth/verify-email", new { userId, token = "bm90LWEtcmVhbC10b2tlbg" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ErrorCodeAsync()).Should().Be("auth.invalid_link");
    }

    [Fact]
    public async Task State_changing_requests_without_the_antiforgery_token_are_refused()
    {
        var raw = factory.CreateClient();
        var response = await raw.PostAsJsonAsync("/api/v1/auth/sign-in", new { email = "a@example.test", password = "whatever password", rememberMe = false }, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ErrorCodeAsync()).Should().Be("auth.antiforgery");
    }

    [Fact]
    public async Task Changing_the_password_signs_out_other_sessions_but_keeps_this_one()
    {
        var (laptop, email, _) = await TestUsers.SignedInAsync(factory);
        var phone = await TestUsers.AnonymousAsync(factory);
        (await phone.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await phone.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.OK);

        var wrongCurrent = await laptop.PostAsync("/api/v1/auth/change-password", new { currentPassword = "not my password", newPassword = "a fresh passphrase" });
        wrongCurrent.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await laptop.PostAsync("/api/v1/auth/change-password", new { currentPassword = TestUsers.Password, newPassword = "a fresh passphrase" }))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await laptop.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await phone.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_copy_of_the_cookie_stops_working_at_sign_out_but_other_devices_stay_signed_in()
    {
        var (laptop, email, _) = await TestUsers.SignedInAsync(factory);
        var phone = await TestUsers.AnonymousAsync(factory);
        await phone.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = true });
        async Task<HttpStatusCode> With(string cookie)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
            request.Headers.Add("Cookie", cookie);
            using var plain = factory.CreateDefaultClient();
            return (await plain.SendAsync(request, Ct)).StatusCode;
        }

        string Copy(ApiClient c) => c.Cookies.GetCookieHeader(new Uri("http://localhost/"));
        var first = Copy(laptop);
        (await With(first)).Should().Be(HttpStatusCode.OK);

        // Signing in again in the same browser replaces the session.
        await laptop.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = true });
        var second = Copy(laptop);
        (await With(first)).Should().Be(HttpStatusCode.Unauthorized);
        (await With(second)).Should().Be(HttpStatusCode.OK);

        await laptop.PostAsync("/api/v1/auth/sign-out");
        (await With(second)).Should().Be(HttpStatusCode.Unauthorized);
        (await phone.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sign_out_everywhere_ends_every_session()
    {
        var (laptop, email, _) = await TestUsers.SignedInAsync(factory);
        var phone = await TestUsers.AnonymousAsync(factory);
        await phone.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = true });

        (await laptop.PostAsync("/api/v1/auth/sign-out-everywhere")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await laptop.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await phone.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Account_endpoints_need_a_session_and_answer_401_problem_json_not_a_redirect()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var response = await client.GetAsync("/api/v1/me");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        (await response.ErrorCodeAsync()).Should().Be("auth.required");
    }

    [Fact]
    public async Task Auth_endpoints_are_rate_limited_per_address()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:AuthPermitPerMinute", "3"));
        var client = new ApiClient(limited.CreateClient());
        await client.RefreshCsrfAsync();

        var codes = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            codes.Add((await client.PostAsync("/api/v1/auth/forgot-password", new { email = TestUsers.NewEmail() })).StatusCode);
        }

        codes.Should().Equal(HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.Accepted, HttpStatusCode.TooManyRequests);
    }
}
