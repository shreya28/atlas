using Atlas.Infrastructure.Http;
using Atlas.Modules.TravelIntelligence.Advice;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.Modules.TravelIntelligence.Weather;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.TravelIntelligence.Features;

/// <param name="State"><c>current</c>, <c>old</c>, <c>unavailable</c> or <c>off</c>.</param>
/// <param name="RetrievedAt">When Atlas got this forecast from the provider.</param>
public sealed record WeatherOutlook(string State, DateTimeOffset? RetrievedAt, string? TimeZone, IReadOnlyList<ForecastDay> Days);

public sealed record PlaceOutlook(string Slug, string Name, string CountryName, IReadOnlyList<int> BestMonths, WeatherOutlook Weather, IReadOnlyList<AdviceLink> Advice);

/// <summary>From one place to the next, in a straight line. The times are estimates and may be missing.</summary>
public sealed record OutlookLeg(string From, string To, double DistanceKm, HourRange? ByRoad, HourRange? ByAir);

public sealed record OutlookResponse(IReadOnlyList<PlaceOutlook> Places, IReadOnlyList<OutlookLeg> Legs);

/// <summary>What to expect at some places of the catalogue, in the order given.</summary>
internal sealed record OutlookQuery(string? Places) : IRequest<OutlookResponse>;

internal sealed class OutlookHandler(IPlaceDirectory directory, ForecastBook forecasts, TravelAdvice advice) : IRequestHandler<OutlookQuery, OutlookResponse>
{
    public const int MaxPlaces = 30;

    public async Task<Result<OutlookResponse>> Handle(OutlookQuery request, CancellationToken cancellationToken)
    {
        var slugs = (request.Places ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (slugs.Length is 0 or > MaxPlaces || slugs.Any(s => s.Length > Forecast.MaxSlug))
        {
            return Error.Validation(new Dictionary<string, string[]> { ["places"] = [$"Name 1 to {MaxPlaces} places."] });
        }

        var found = new Dictionary<string, PlaceGuide>(StringComparer.OrdinalIgnoreCase);
        foreach (var slug in slugs.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (await directory.GuideAsync(slug, cancellationToken).ConfigureAwait(false) is { } guide)
            {
                found[slug] = guide;
            }
        }

        // A trip may still name a place that has left the catalogue. The others are worth showing without it.
        var route = slugs.Where(found.ContainsKey).Select(s => found[s].Place).ToList();
        var weather = await forecasts.FindAsync([.. found.Values.Select(g => g.Place)], cancellationToken).ConfigureAwait(false);
        var links = await advice.FindAsync(found.Values.Select(g => g.Place.CountryName), cancellationToken).ConfigureAwait(false);
        return new OutlookResponse(
            [.. found.Values.Select(g => new PlaceOutlook(g.Place.Slug, g.Place.Name, g.Place.CountryName, g.BestMonths, ToResponse(weather[g.Place.Slug]), links[g.Place.CountryName]))],
            [.. route.Zip(route.Skip(1)).Where(l => l.First.Slug != l.Second.Slug).Select(l => Leg(l.First, l.Second))]);
    }

    private static WeatherOutlook ToResponse(FoundForecast f) =>
        new(f.State.ToString().ToLowerInvariant(), f.Forecast?.FetchedAt, f.Forecast?.TimeZone, f.Forecast?.Days ?? []);

    private static OutlookLeg Leg(PlaceRef from, PlaceRef to)
    {
        var km = Math.Round(TravelEstimates.DistanceKm(from.Latitude, from.Longitude, to.Latitude, to.Longitude), 1);
        return new(from.Slug, to.Slug, km, TravelEstimates.ByRoad(km), TravelEstimates.ByAir(km));
    }
}

internal static class IntelligenceEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/outlook", async (string? places, ISender sender, CancellationToken ct) =>
                (await sender.Send(new OutlookQuery(places), ct).ConfigureAwait(false)).ToHttpResult())
            .WithTags("Travel intelligence")
            .AllowAnonymous()
            .WithSummary("Forecast, season, official travel advice and distances for places of the catalogue, given as slugs with commas between.");
}
