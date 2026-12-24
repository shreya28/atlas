using Atlas.SharedKernel.Contracts;

namespace Atlas.Modules.Statistics.Domain;

/// <summary>What there is to count from.</summary>
internal sealed record TravelSources(
    IReadOnlyList<PastTrip> Trips,
    IReadOnlyList<VisitedMark> Marks,
    IReadOnlyDictionary<string, PlaceOrigin> Origins,
    IReadOnlyList<CountryRef> Countries,
    IReadOnlyList<MemoryCount> Memories);

/// <summary>A place that was visited, with the year if it is known.</summary>
internal sealed record Visit(string PlaceKey, string? CountryKey, string? CountryName, string? CountryCode, string? Continent, int? Year, Guid? TripId);

/// <param name="Km">Whole kilometres, so that sums over trips, years and everything always agree.</param>
internal sealed record CountedTrip(PastTrip Trip, int Days, int Km, bool KmIsPartial)
{
    /// <summary>A trip over New Year belongs to the year it started. Only its days are split.</summary>
    public int Year => Trip.StartDate.Year;
}

/// <summary>Everything counted once. All the numbers the pages show come from here.</summary>
internal sealed class TravelRecord
{
    private TravelRecord(IReadOnlyList<CountedTrip> trips, IReadOnlyList<Visit> visits, IReadOnlyList<DateOnly> days, IReadOnlyList<MemoryCount> memories) =>
        (Trips, Visits, Days, Memories) = (trips, visits, days, memories);

    public IReadOnlyList<CountedTrip> Trips { get; }

    public IReadOnlyList<Visit> Visits { get; }

    /// <summary>Each calendar day once, even if two trips overlap.</summary>
    public IReadOnlyList<DateOnly> Days { get; }

    public IReadOnlyList<MemoryCount> Memories { get; }

    public static TravelRecord From(TravelSources s, Func<PastStop, PastStop, double> kilometres)
    {
        var byName = s.Countries.GroupBy(c => Fold(c.Name)).ToDictionary(g => g.Key, g => g.First());
        var trips = s.Trips.Select(t =>
        {
            var located = t.Stops.Where(p => p is { Latitude: not null, Longitude: not null }).ToList();
            var km = located.Zip(located.Skip(1), kilometres).Sum();
            return new CountedTrip(t, t.EndDate.DayNumber - t.StartDate.DayNumber + 1, (int)Math.Round(km, MidpointRounding.AwayFromZero), located.Count < t.Stops.Count);
        }).ToList();

        Visit OnTrip(PastTrip trip, PastStop stop)
        {
            var year = (stop.ArriveOn ?? trip.StartDate).Year;
            if (stop.Slug is not null && s.Origins.TryGetValue(stop.Slug, out var origin)) return At(origin, year, trip.Id);
            // Typed by hand: the same name in the same country is the same place. A country we know gets its proper name.
            var typed = string.IsNullOrWhiteSpace(stop.Country) ? null : stop.Country.Trim();
            var known = typed is null ? null : byName.GetValueOrDefault(Fold(typed));
            var country = known?.Code ?? (typed is null ? null : $"~{Fold(typed)}");
            return new($"~{Fold(stop.Name)}|{country}", country, known?.Name ?? typed, known?.Code, known?.Continent, year, trip.Id);
        }

        var visits = s.Trips.SelectMany(t => t.Stops.Select(p => OnTrip(t, p))).Concat(s.Marks.Select(m => At(m.Place, m.Year, null))).ToList();
        var days = s.Trips.SelectMany(t => Enumerable.Range(0, t.EndDate.DayNumber - t.StartDate.DayNumber + 1).Select(t.StartDate.AddDays)).Distinct().Order().ToList();
        return new(trips, visits, days, s.Memories);

        static Visit At(PlaceOrigin p, int? year, Guid? trip) => new(p.Slug, p.Country.Code, p.Country.Name, p.Country.Code, p.Country.Continent, year, trip);
    }

    /// <summary>The first year each thing was visited; null if no visit to it has a year.</summary>
    public static IReadOnlyDictionary<string, int?> FirstYears(IEnumerable<Visit> visits, Func<Visit, string?> key) =>
        visits.Where(v => key(v) is not null).GroupBy(v => key(v)!).ToDictionary(g => g.Key, g => g.Min(v => v.Year));

    private static string Fold(string text) => string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToUpperInvariant();
}
