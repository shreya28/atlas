namespace Atlas.SharedKernel.Contracts;

/// <summary>A day of a forecast. <see cref="RainChance"/> is in percent, null if the provider gave none.</summary>
public sealed record WeatherDay(DateOnly Date, string Summary, int MinC, int MaxC, int? RainChance);

/// <summary>What is forecast for the days asked about. No days: they are too far ahead, or over.</summary>
public sealed record PlaceWeather(DateTimeOffset RetrievedAt, string Source, IReadOnlyList<WeatherDay> Days);

/// <summary>A straight line and the rough hours made from it. Hours are null where that way of travel makes no sense.</summary>
public sealed record TravelDistance(double Km, double? RoadHoursFrom, double? RoadHoursTo, double? AirHoursFrom, double? AirHoursTo);

/// <summary>Weather and distances for other modules (implemented by Travel intelligence).</summary>
public interface ITravelFacts
{
    /// <summary>Null when there is no forecast to be had at all.</summary>
    Task<PlaceWeather?> WeatherAsync(PlaceRef place, DateOnly from, DateOnly to, CancellationToken cancellationToken);

    TravelDistance Between(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude);
}
