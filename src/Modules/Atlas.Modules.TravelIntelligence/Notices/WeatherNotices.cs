using System.Globalization;
using Atlas.Modules.TravelIntelligence.Advice;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.Modules.TravelIntelligence.Weather;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.TravelIntelligence.Notices;

/// <summary>Tells the people on a trip, once, what weather to pack for: one or two days before it starts, and only from a current forecast.</summary>
internal sealed class WeatherNotices(IntelligenceDbContext db, ITripDirectory trips, IPlaceDirectory places, ForecastBook forecasts, INotifier notifier, IClock clock)
{
    private const int RainyChance = 50;

    public async Task<int> SendAsync(CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var starting = await trips.StartingAsync(today.AddDays(1), today.AddDays(2), ct).ConfigureAwait(false);
        var ids = starting.Select(t => t.Id).ToList();
        var told = (await db.TripNotices.AsNoTracking().Where(n => ids.Contains(n.TripId)).ToListAsync(ct).ConfigureAwait(false)).Select(n => (n.TripId, n.StartDate)).ToHashSet();
        var sent = 0;
        foreach (var trip in starting.Where(t => t.FirstPlace is not null && !told.Contains((t.Id, t.StartDate))))
        {
            // Without a current forecast there is nothing worth saying yet; the next round tries again.
            if (await places.FindAsync(trip.FirstPlace!, ct).ConfigureAwait(false) is not { } place
                || (await forecasts.FindAsync([place], ct).ConfigureAwait(false))[place.Slug] is not { State: ForecastState.Current, Forecast: { } forecast }
                || Text(trip, place.Name, forecast) is not { } text)
            {
                continue;
            }

            // Whoever stores the row sends the notice, so that two instances don't both do it.
            if (await db.Database.ExecuteSqlAsync($"INSERT INTO intelligence.trip_notices (trip_id, start_date, sent_at) VALUES ({trip.Id}, {trip.StartDate}, {clock.UtcNow}) ON CONFLICT DO NOTHING", ct).ConfigureAwait(false) == 1)
            {
                await notifier.NotifyAsync(trip.Members, new("trip.weather", text, $"/trips/{trip.Id}", null, $"weather:{trip.Id}"), ct).ConfigureAwait(false);
                sent++;
            }
        }

        return sent;
    }

    internal static string? Text(TripStart trip, string place, Forecast forecast)
    {
        var days = forecast.Days.Where(d => d.Date >= trip.StartDate && d.Date <= trip.EndDate).Take(7).ToList();
        if (days.Count == 0)
        {
            return null;
        }

        static string Degrees(double value) => Math.Round(value, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);
        var rainy = days.Count(d => d.RainChance >= RainyChance);
        var rain = rainy == 0 ? "rain is unlikely" : days.Count == 1 ? "rain is likely" : $"rain is likely on {rainy} of {days.Count} days";
        return $"“{trip.Title}” starts on {trip.StartDate.ToString("d MMMM", CultureInfo.InvariantCulture)}. Forecast for {place}: {Degrees(days.Min(d => d.MinC))} to {Degrees(days.Max(d => d.MaxC))} °C, {rain}.";
    }
}

internal sealed class IntelligenceTripData(IntelligenceDbContext db) : ITripDataOwner
{
    public Task DeleteForTripsAsync(IReadOnlyCollection<Guid> tripIds, CancellationToken cancellationToken) =>
        db.TripNotices.Where(n => tripIds.Contains(n.TripId)).ExecuteDeleteAsync(cancellationToken);
}

/// <summary>Once an hour: the list of travel advice when it is due, and notices about trips that start soon (Intelligence:CheckMinutes; 0 turns it off, as in tests).</summary>
internal sealed partial class IntelligenceWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<IntelligenceWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = configuration.GetValue("Intelligence:CheckMinutes", 60);
        if (minutes <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        do
        {
            await TryAsync("travel advice", (s, ct) => s.GetRequiredService<GovUkFeed>().UpdateAsync(ct), stoppingToken).ConfigureAwait(false);
            await TryAsync("weather notices", (s, ct) => s.GetRequiredService<WeatherNotices>().SendAsync(ct), stoppingToken).ConfigureAwait(false);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    private async Task TryAsync(string what, Func<IServiceProvider, CancellationToken, Task<int>> work, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            if (await work(scope.ServiceProvider, ct).ConfigureAwait(false) is > 0 and var count)
            {
                LogDone(what, count);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            LogFailed(ex, what);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Updated {What}: {Count}")]
    private partial void LogDone(string what, int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Updating {What} failed; will retry")]
    private partial void LogFailed(Exception ex, string what);
}
