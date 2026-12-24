using Atlas.Infrastructure.Http;
using Atlas.Modules.Statistics.Domain;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace Atlas.Modules.Statistics.Features;

/// <param name="KmIsPartial">Some places on the routes have no known position, so the real distance is longer.</param>
public sealed record TravelTotals(int Trips, int Days, int Km, bool KmIsPartial, int Countries, int Continents, int Places, int Entries, int Media);

public sealed record TripRef(Guid Id, string Title, int Days);

/// <param name="Countries">Countries visited that year.</param>
/// <param name="NewCountries">Names of those visited for the first time, as far as the years are known.</param>
public sealed record TravelYear(int Year, int Trips, int Days, int Km, int Countries, IReadOnlyList<string> NewCountries, int Places, int Entries, int Media, TripRef? LongestTrip);

/// <param name="Code">ISO 3166-1 alpha-2; null for a country that isn't in the catalogue.</param>
/// <param name="FirstYear">Null if no visit has a year.</param>
public sealed record TravelCountry(string? Code, string Name, string? Continent, int Places, int Trips, int? FirstYear);

public sealed record TravelTrip(Guid Id, string Title, DateOnly StartDate, DateOnly EndDate, int Days, int Km, IReadOnlyList<string> Places);

public sealed record AchievementResponse(string Code, string Group, string Title, string Description, int Target, int Value, bool Reached, int? ReachedIn);

/// <param name="ThisYear">The year that isn't over yet.</param>
/// <param name="DaysByMonth">Days on trips in January to December, over all years.</param>
public sealed record StatisticsResponse(
    int ThisYear,
    TravelTotals Totals,
    IReadOnlyList<TravelYear> Years,
    IReadOnlyList<int> DaysByMonth,
    IReadOnlyList<TravelCountry> Countries,
    IReadOnlyList<TravelTrip> Trips,
    IReadOnlyList<AchievementResponse> Achievements);

internal sealed record StatisticsQuery(Guid UserId) : IRequest<StatisticsResponse>;

internal sealed class StatisticsHandler(ITripHistory trips, IPlaceHistory places, IMemoryCounts memories, ITravelFacts facts, IClock clock) : IRequestHandler<StatisticsQuery, StatisticsResponse>
{
    public async Task<Result<StatisticsResponse>> Handle(StatisticsQuery request, CancellationToken cancellationToken)
    {
        var past = await trips.CompletedAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        var slugs = past.SelectMany(t => t.Stops).Select(s => s.Slug).OfType<string>().Distinct().ToList();
        var record = TravelRecord.From(
            new(
                past,
                await places.MarkedAsync(request.UserId, cancellationToken).ConfigureAwait(false),
                await places.OriginsAsync(slugs, cancellationToken).ConfigureAwait(false),
                await places.CountriesAsync(cancellationToken).ConfigureAwait(false),
                await memories.ByYearAsync(request.UserId, cancellationToken).ConfigureAwait(false)),
            (a, b) => facts.Between(a.Latitude!.Value, a.Longitude!.Value, b.Latitude!.Value, b.Longitude!.Value).Km);
        return Describe(record, clock.UtcNow.Year);
    }

    internal static StatisticsResponse Describe(TravelRecord r, int thisYear)
    {
        var firstYear = TravelRecord.FirstYears(r.Visits, v => v.CountryKey);
        static int Count(IEnumerable<Visit> visits, Func<Visit, string?> key) => visits.Select(key).OfType<string>().Distinct().Count();

        var countries = r.Visits.Where(v => v.CountryKey is not null).GroupBy(v => v.CountryKey!)
            .Select(g => (Key: g.Key, Country: new TravelCountry(g.First().CountryCode, g.First().CountryName!, g.First().Continent, Count(g, v => v.PlaceKey), g.Select(v => v.TripId).OfType<Guid>().Distinct().Count(), firstYear[g.Key])))
            .OrderByDescending(c => c.Country.Places).ThenBy(c => c.Country.Name, StringComparer.OrdinalIgnoreCase).ToList();

        var years = r.Trips.Select(t => t.Year).Concat(r.Days.Select(d => d.Year)).Concat(r.Visits.Select(v => v.Year).OfType<int>()).Concat(r.Memories.Select(m => m.Year)).Distinct().OrderDescending();
        var byYear = years.Select(year =>
        {
            var trips = r.Trips.Where(t => t.Year == year).ToList();
            var visits = r.Visits.Where(v => v.Year == year).ToList();
            var kept = r.Memories.SingleOrDefault(m => m.Year == year);
            var longest = trips.OrderByDescending(t => t.Days).ThenBy(t => t.Trip.StartDate).FirstOrDefault();
            return new TravelYear(
                year,
                trips.Count,
                r.Days.Count(d => d.Year == year),
                trips.Sum(t => t.Km),
                Count(visits, v => v.CountryKey),
                [.. countries.Where(c => c.Country.FirstYear == year).Select(c => c.Country.Name).Order(StringComparer.OrdinalIgnoreCase)],
                Count(visits, v => v.PlaceKey),
                kept?.Entries ?? 0,
                kept?.Media ?? 0,
                longest is null ? null : new(longest.Trip.Id, longest.Trip.Title, longest.Days));
        }).ToList();

        return new(
            thisYear,
            new(
                r.Trips.Count,
                r.Days.Count,
                r.Trips.Sum(t => t.Km),
                r.Trips.Any(t => t.KmIsPartial),
                countries.Count,
                Count(r.Visits, v => v.Continent),
                Count(r.Visits, v => v.PlaceKey),
                r.Memories.Sum(m => m.Entries),
                r.Memories.Sum(m => m.Media)),
            byYear,
            [.. Enumerable.Range(1, 12).Select(m => r.Days.Count(d => d.Month == m))],
            [.. countries.Select(c => c.Country)],
            [.. r.Trips.OrderByDescending(t => t.Trip.StartDate).ThenByDescending(t => t.Trip.Id).Select(t => new TravelTrip(t.Trip.Id, t.Trip.Title, t.Trip.StartDate, t.Trip.EndDate, t.Days, t.Km, [.. t.Trip.Stops.Select(s => s.Name)]))],
            [.. Achievements.For(r).Select(a => new AchievementResponse(a.Code, a.Group, a.Title, a.Description, a.Target, a.Value, a.Reached, a.ReachedIn))]);
    }
}

internal static class StatisticsEndpoints
{
    public static void Map(RouteGroupBuilder api) =>
        api.MapGet("/statistics", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new StatisticsQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithTags("Statistics")
            .RequireAuthorization()
            .WithSummary("Your travel statistics and achievements, counted now from your finished trips, visited places and memories.");
}
