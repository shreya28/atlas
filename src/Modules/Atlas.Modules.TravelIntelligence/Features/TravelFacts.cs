using Atlas.Modules.TravelIntelligence.Weather;
using Atlas.SharedKernel.Contracts;

namespace Atlas.Modules.TravelIntelligence.Features;

/// <summary>The same forecasts and estimates that the pages show, for other modules.</summary>
internal sealed class TravelFacts(ForecastBook forecasts) : ITravelFacts
{
    public async Task<PlaceWeather?> WeatherAsync(PlaceRef place, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var found = (await forecasts.FindAsync([place], cancellationToken).ConfigureAwait(false))[place.Slug];
        return found.Forecast is not { } forecast
            ? null
            : new(forecast.FetchedAt, "Open-Meteo.com", [.. forecast.Days.Where(d => d.Date >= from && d.Date <= to)
                .Select(d => new WeatherDay(d.Date, Describe(d.Code), Whole(d.MinC), Whole(d.MaxC), d.RainChance))]);
    }

    public TravelDistance Between(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude)
    {
        var km = Math.Round(TravelEstimates.DistanceKm(fromLatitude, fromLongitude, toLatitude, toLongitude), 1);
        var (road, air) = (TravelEstimates.ByRoad(km), TravelEstimates.ByAir(km));
        return new(km, road?.From, road?.To, air?.From, air?.To);
    }

    private static int Whole(double degrees) => (int)Math.Round(degrees, MidpointRounding.AwayFromZero);

    /// <summary>WMO weather codes, as Open-Meteo sends them.</summary>
    internal static string Describe(int code) => code switch
    {
        0 => "clear",
        1 or 2 => "partly cloudy",
        3 => "cloudy",
        45 or 48 => "fog",
        >= 51 and <= 57 => "drizzle",
        >= 61 and <= 67 => "rain",
        >= 71 and <= 77 or 85 or 86 => "snow",
        >= 80 and <= 82 => "showers",
        >= 95 => "thunderstorms",
        _ => "mixed",
    };
}
