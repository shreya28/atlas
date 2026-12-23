using System.Text;

namespace Atlas.AI.Providers;

/// <summary>Small HTTP helpers shared by the provider adapters.</summary>
internal static class ProviderHttp
{
    internal const int MaxErrorBodyBytes = 64 * 1024;

    /// <summary>Never follows redirects: an answer from the provider must not decide where prompts and keys are sent next.</summary>
    public static SocketsHttpHandler CreateHandler(bool useProxy = true) =>
        new() { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AllowAutoRedirect = false, UseProxy = useProxy };

    /// <summary>Reads at most 64 KB of an error body, so a misbehaving server cannot make the app buffer megabytes.</summary>
    public static async Task<string> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            var buffer = new byte[MaxErrorBodyBytes];
            var total = 0;
            int read;
            while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
                total += read;
            return Encoding.UTF8.GetString(buffer, 0, total);
        }
    }
}
