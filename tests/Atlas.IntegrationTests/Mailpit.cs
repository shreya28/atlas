using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Atlas.IntegrationTests;

/// <summary>Reads the emails the API really sent, through Mailpit's HTTP API.</summary>
public sealed partial class Mailpit(Uri baseAddress) : IDisposable
{
    // A short per-request timeout: under heavy parallel load the container's forwarded port can stall or reset a connection.
    private readonly HttpClient _http = new() { BaseAddress = baseAddress, Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>Waits for the newest email to <paramref name="to"/> whose subject contains <paramref name="subjectContains"/>.</summary>
    public async Task<MailMessage> WaitForAsync(string to, string subjectContains, int expectedCount = 1)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        Exception? lastError = null;
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var search = await _http.GetFromJsonAsync<SearchResult>($"/api/v1/search?query={Uri.EscapeDataString($"to:\"{to}\"")}");
                var matches = search!.Messages.Where(m => m.Subject.Contains(subjectContains, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matches.Count >= expectedCount)
                {
                    // Mailpit lists newest first.
                    return (await _http.GetFromJsonAsync<MailMessage>($"/api/v1/message/{matches[0].Id}"))!;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                // A dropped or stalled connection to the test mailbox is not the API's fault: poll again until the deadline.
                lastError = ex;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"No email to {to} with subject containing '{subjectContains}' arrived within 20 seconds.", lastError);
    }

    public void Dispose() => _http.Dispose();

    public async Task<int> CountAsync(string to, string subjectContains)
    {
        var search = await _http.GetFromJsonAsync<SearchResult>($"/api/v1/search?query={Uri.EscapeDataString($"to:\"{to}\"")}");
        return search!.Messages.Count(m => m.Subject.Contains(subjectContains, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<int> CountAsync(string to)
    {
        var search = await _http.GetFromJsonAsync<SearchResult>($"/api/v1/search?query={Uri.EscapeDataString($"to:\"{to}\"")}");
        return search!.Messages.Count;
    }

    public sealed record SearchResult([property: JsonPropertyName("messages")] List<Summary> Messages);

    public sealed record Summary([property: JsonPropertyName("ID")] string Id, [property: JsonPropertyName("Subject")] string Subject);

    public sealed record MailMessage(
        [property: JsonPropertyName("Subject")] string Subject,
        [property: JsonPropertyName("Text")] string Text,
        [property: JsonPropertyName("HTML")] string Html)
    {
        /// <summary>The user id and token from the first Atlas link in the email (verify-email or reset-password).</summary>
        public (Guid UserId, string Token) LinkParameters()
        {
            var match = LinkPattern().Match(Text);
            if (!match.Success)
            {
                throw new InvalidOperationException("No account link found in the email:\n" + Text);
            }

            return (Guid.Parse(match.Groups["user"].Value), match.Groups["token"].Value);
        }
    }

    [GeneratedRegex(@"/(verify-email|reset-password)\?user=(?<user>[0-9a-f-]{36})&token=(?<token>[A-Za-z0-9_-]+)")]
    private static partial Regex LinkPattern();
}
