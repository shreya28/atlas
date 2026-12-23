using System.Text.Json;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.TravelIntelligence.Weather;

internal enum ForecastState
{
    /// <summary>From the last few hours.</summary>
    Current,

    /// <summary>Older than it should be, because a newer one couldn't be had. The page says so.</summary>
    Old,

    /// <summary>There is none, or only one too old to be of use.</summary>
    Unavailable,

    /// <summary>This installation has no weather provider.</summary>
    Off,
}

internal sealed record FoundForecast(ForecastState State, Forecast? Forecast);

/// <summary>Shared by all requests: one question to the provider at a time, and a pause after it failed.</summary>
internal sealed class ForecastGate : IDisposable
{
    public SemaphoreSlim Turn { get; } = new(1, 1);

    public DateTimeOffset NotBefore { get; set; }

    public void Dispose() => Turn.Dispose();
}

/// <summary>
/// Forecasts for catalogue places: the stored one while it is fresh, otherwise a new one. A provider that is slow or down
/// costs a visitor a few seconds at most, and only if there is nothing stored to show.
/// </summary>
internal sealed partial class ForecastBook(IntelligenceDbContext db, OpenMeteo provider, WeatherSettings settings, ForecastGate gate, IClock clock, ILogger<ForecastBook> logger)
{
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(3);
    public static readonly TimeSpan Usable = TimeSpan.FromHours(48);
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    public async Task<IReadOnlyDictionary<string, FoundForecast>> FindAsync(IReadOnlyList<PlaceRef> places, CancellationToken ct)
    {
        if (!settings.Enabled)
        {
            return places.ToDictionary(p => p.Slug, _ => new FoundForecast(ForecastState.Off, null));
        }

        var stored = await StoredAsync(places, ct).ConfigureAwait(false);
        if (Due(places, stored).Count > 0)
        {
            // With something to show, nobody waits for a request that somebody else has already made.
            var wait = places.Any(p => !IsUsable(stored.GetValueOrDefault(p.Slug))) ? Patience : TimeSpan.Zero;
            if (await gate.Turn.WaitAsync(wait, ct).ConfigureAwait(false))
            {
                try
                {
                    stored = await StoredAsync(places, ct).ConfigureAwait(false);
                    var due = Due(places, stored);
                    if (due.Count > 0 && clock.UtcNow >= gate.NotBefore && await RefreshAsync(due, ct).ConfigureAwait(false))
                    {
                        stored = await StoredAsync(places, ct).ConfigureAwait(false);
                    }
                }
                finally
                {
                    gate.Turn.Release();
                }
            }
        }

        return places.ToDictionary(p => p.Slug, p =>
        {
            var found = stored.GetValueOrDefault(p.Slug);
            return !IsUsable(found) ? new FoundForecast(ForecastState.Unavailable, null) : new(IsFresh(found) ? ForecastState.Current : ForecastState.Old, found);
        });
    }

    private async Task<Dictionary<string, Forecast>> StoredAsync(IReadOnlyList<PlaceRef> places, CancellationToken ct)
    {
        var slugs = places.Select(p => p.Slug).ToList();
        return await db.Forecasts.AsNoTracking().Where(f => slugs.Contains(f.PlaceSlug)).ToDictionaryAsync(f => f.PlaceSlug, ct).ConfigureAwait(false);
    }

    private List<PlaceRef> Due(IReadOnlyList<PlaceRef> places, Dictionary<string, Forecast> stored) => [.. places.Where(p => !IsFresh(stored.GetValueOrDefault(p.Slug)))];

    private bool IsFresh(Forecast? f) => f is not null && clock.UtcNow - f.FetchedAt < Fresh;

    private bool IsUsable(Forecast? f) => f is not null && clock.UtcNow - f.FetchedAt < Usable;

    private async Task<bool> RefreshAsync(List<PlaceRef> places, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);
        try
        {
            var found = await provider.ReadAsync(places, limit.Token).ConfigureAwait(false);
            var now = clock.UtcNow;
            for (var i = 0; i < places.Count; i++)
            {
                var days = JsonSerializer.Serialize(found[i].Days, JsonSerializerOptions.Web);
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO intelligence.forecasts (place_slug, time_zone, days, fetched_at) VALUES ({places[i].Slug}, {found[i].TimeZone}, {days}::jsonb, {now})
                    ON CONFLICT (place_slug) DO UPDATE SET time_zone = excluded.time_zone, days = excluded.days, fetched_at = excluded.fetched_at
                    """, ct).ConfigureAwait(false);
            }

            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            gate.NotBefore = clock.UtcNow + Pause;
            LogFailed(ex.GetType().Name);
            return false;
        }
    }

    // Only the kind of failure: the message of an HTTP failure can hold the address, and that can hold a key.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The weather provider failed ({Kind}); stored forecasts are used for now")]
    private partial void LogFailed(string kind);
}
