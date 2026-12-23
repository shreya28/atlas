using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Atlas.IntegrationTests;

/// <summary>A browser-like client: keeps cookies and sends the antiforgery header, as the web app does.</summary>
public sealed class ApiClient(HttpClient http, CookieContainer? cookies = null)
{
    /// <summary>The session cookies, for connections that are not plain HTTP calls.</summary>
    public CookieContainer Cookies { get; } = cookies ?? new();

    public HttpClient Http { get; } = http;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Fetches a fresh antiforgery token. Needed at start and after every sign-in or sign-out.</summary>
    public async Task RefreshCsrfAsync()
    {
        var csrf = await Http.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf", Ct);
        Http.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        Http.DefaultRequestHeaders.Add("X-XSRF-TOKEN", csrf.GetProperty("token").GetString());
    }

    public async Task<HttpResponseMessage> PostAsync(string url, object? body = null)
    {
        var response = await Http.PostAsJsonAsync(url, body ?? new { }, Ct);
        if (url.Contains("/auth/sign-", StringComparison.Ordinal) || url.EndsWith("/me/delete", StringComparison.Ordinal))
        {
            await RefreshCsrfAsync();
        }

        return response;
    }

    public Task<HttpResponseMessage> PutAsync(string url, object body) => Http.PutAsJsonAsync(url, body, Ct);

    public Task<HttpResponseMessage> DeleteAsync(string url) => Http.DeleteAsync(url, Ct);

    public Task<HttpResponseMessage> GetAsync(string url) => Http.GetAsync(url, Ct);

    /// <summary>PUT or DELETE without a body, such as saving a place.</summary>
    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url) => Http.SendAsync(new HttpRequestMessage(method, url), Ct);

    public async Task<JsonElement> GetJsonAsync(string url)
    {
        var response = await Http.GetAsync(url, Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }
}

public static class TestUsers
{
    public const string Password = "correct horse battery";

    public static string NewEmail(string prefix = "traveller") => $"{prefix}-{Guid.NewGuid():N}@example.test";

    public static async Task<ApiClient> AnonymousAsync(AtlasApiFactory factory)
    {
        var cookies = new CookieContainer();
        var client = new ApiClient(factory.CreateDefaultClient(new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler(cookies)), cookies);
        await client.RefreshCsrfAsync();
        return client;
    }

    /// <summary>Registers, confirms the email through the real link, and signs in.</summary>
    public static async Task<(ApiClient Client, string Email, Guid UserId)> SignedInAsync(AtlasApiFactory factory, string displayName = "Asha Rao")
    {
        var client = await AnonymousAsync(factory);
        var email = NewEmail();
        (await client.PostAsync("/api/v1/auth/register", new { email, password = Password, displayName, acceptTerms = true }))
            .StatusCode.Should().Be(HttpStatusCode.Accepted);

        var (userId, token) = (await factory.Mail.WaitForAsync(email, "Confirm your email")).LinkParameters();
        (await client.PostAsync("/api/v1/auth/verify-email", new { userId, token })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var signIn = await client.PostAsync("/api/v1/auth/sign-in", new { email, password = Password, rememberMe = false });
        signIn.StatusCode.Should().Be(HttpStatusCode.OK, await signIn.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return (client, email, userId);
    }

    public static async Task<string> ErrorCodeAsync(this HttpResponseMessage response)
    {
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(TestContext.Current.CancellationToken);
        return problem.TryGetProperty("errorCode", out var code) ? code.GetString()! : "(none)";
    }
}
