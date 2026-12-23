namespace Atlas.Modules.TravelIntelligence.Features;

/// <summary>From how many to how many hours.</summary>
public sealed record HourRange(double From, double To);

/// <summary>
/// Rough travel times from the straight-line distance alone. The free routing services don't allow use in a product, and a
/// range that says it is an estimate is more honest than an exact time for a road nobody looked up.
/// </summary>
internal static class TravelEstimates
{
    public const double LongestDriveKm = 600;
    public const double ShortestFlightKm = 250;
    private const double EarthRadiusKm = 6371.0088;

    public static double DistanceKm(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double degrees) => degrees * Math.PI / 180;
        var (dLat, dLon) = (Rad(lat2 - lat1), Rad(lon2 - lon1));
        var a = Math.Pow(Math.Sin(dLat / 2), 2) + (Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Pow(Math.Sin(dLon / 2), 2));
        return 2 * EarthRadiusKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>Roads are 1.2 to 1.5 times as long as the straight line, at 70 down to 45 km/h over the whole way.</summary>
    public static HourRange? ByRoad(double km) => km is < 1 or > LongestDriveKm ? null : new(Half(km * 1.2 / 70, down: true), Half(km * 1.5 / 45, down: false));

    /// <summary>In the air on a direct flight: half an hour to climb and land, and 750 to 850 km/h between.</summary>
    public static HourRange? ByAir(double km) => km < ShortestFlightKm ? null : new(Half(0.5 + (km / 850), down: true), Half(0.5 + (km / 750), down: false));

    private static double Half(double hours, bool down) => Math.Max(0.5, (down ? Math.Floor(hours * 2) : Math.Ceiling(hours * 2)) / 2);
}
