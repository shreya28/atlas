using System.Globalization;
using System.Text.Json;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.Extensions.Configuration;

namespace Atlas.Modules.TravelIntelligence.Weather;

/// <summary>
/// Weather:Enabled turns forecasts on. The free service is for non-commercial use only, so they are off unless switched on;
/// a commercial launch needs Weather:ApiKey with Weather:BaseUrl from Open-Meteo's paid plan, or another provider.
/// </summary>
internal sealed class WeatherSettings(IConfiguration configuration)
{
    public bool Enabled { get; } = configuration.GetValue("Weather:Enabled", false);

    public Uri BaseUrl { get; } = new(configuration["Weather:BaseUrl"] ?? "https://api.open-meteo.com/");

    public string? ApiKey { get; } = configuration["Weather:ApiKey"];
}

/// <summary>Asks Open-Meteo for daily forecasts. It learns the coordinates of catalogue places, and nothing about who is asking.</summary>
internal sealed class OpenMeteo(HttpClient http, WeatherSettings settings)
{
    public const int Days = 16;

    private const string Fields = "weather_code,temperature_2m_max,temperature_2m_min,precipitation_sum,precipitation_probability_max,wind_speed_10m_max,sunrise,sunset";

    public async Task<IReadOnlyList<(string TimeZone, IReadOnlyList<ForecastDay> Days)>> ReadAsync(IReadOnlyList<PlaceRef> places, CancellationToken ct)
    {
        static string List(IEnumerable<double> values) => string.Join(',', values.Select(v => v.ToString("0.####", CultureInfo.InvariantCulture)));
        var query = $"v1/forecast?latitude={List(places.Select(p => p.Latitude))}&longitude={List(places.Select(p => p.Longitude))}&daily={Fields}&timezone=auto&forecast_days={Days}";
        if (!string.IsNullOrEmpty(settings.ApiKey))
        {
            query += $"&apikey={Uri.EscapeDataString(settings.ApiKey)}";
        }

        var text = await http.GetStringAsync(new Uri(query, UriKind.Relative), ct).ConfigureAwait(false);
        var found = Parse(text);
        return found.Count == places.Count ? found : throw new FormatException("The forecast is not about the places that were asked for.");
    }

    /// <summary>One place comes back as an object, several as a list. Days without a temperature (the far end of the range) are left out.</summary>
    internal static IReadOnlyList<(string TimeZone, IReadOnlyList<ForecastDay> Days)> Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        try
        {
            return root.ValueKind == JsonValueKind.Array ? [.. root.EnumerateArray().Select(One)] : [One(root)];
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or IndexOutOfRangeException)
        {
            throw new FormatException("The forecast doesn’t look the way it should.", ex);
        }
    }

    private static (string, IReadOnlyList<ForecastDay>) One(JsonElement place)
    {
        var daily = place.GetProperty("daily");
        var days = new List<ForecastDay>();
        double? Number(string field, int i) => daily.GetProperty(field)[i] is { ValueKind: JsonValueKind.Number } n ? n.GetDouble() : null;
        TimeOnly? Time(string field, int i) => daily.GetProperty(field)[i].GetString() is { } t && DateTime.TryParse(t, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? TimeOnly.FromDateTime(at) : null;
        for (var i = 0; i < daily.GetProperty("time").GetArrayLength(); i++)
        {
            if (Number("temperature_2m_max", i) is not { } max || Number("temperature_2m_min", i) is not { } min || Number("weather_code", i) is not { } code)
            {
                continue;
            }

            days.Add(new(
                DateOnly.ParseExact(daily.GetProperty("time")[i].GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), (int)code, max, min,
                Number("precipitation_sum", i), (int?)Number("precipitation_probability_max", i), Number("wind_speed_10m_max", i), Time("sunrise", i), Time("sunset", i)));
        }

        return days.Count > 0 ? (place.GetProperty("timezone").GetString()!, days) : throw new FormatException("The forecast has no days.");
    }
}
