namespace Atlas.Modules.Statistics.Domain;

/// <param name="Value">How far the person is, which may be beyond the target.</param>
/// <param name="ReachedIn">The year it was reached, if the years are known.</param>
internal sealed record Achievement(string Code, string Group, string Title, string Description, int Target, int Value, int? ReachedIn)
{
    public bool Reached => Value >= Target;
}

/// <summary>
/// Fixed goals over the counted record. They are worked out, not awarded: if a trip is deleted, what depended on it goes too.
/// </summary>
internal static class Achievements
{
    /// <summary>Something that adds up over the years. Amounts without a year count, but can't say when.</summary>
    private sealed class Tally(IEnumerable<(int? Year, int Amount)> parts)
    {
        private readonly List<(int? Year, int Amount)> _parts = [.. parts];

        public int Total => _parts.Sum(p => p.Amount);

        public int? ReachedIn(int target)
        {
            var sum = 0;
            foreach (var year in _parts.Where(p => p.Year is not null).GroupBy(p => p.Year!.Value).OrderBy(g => g.Key))
            {
                sum += year.Sum(p => p.Amount);
                if (sum >= target) return year.Key;
            }
            return null;
        }
    }

    public static IReadOnlyList<Achievement> For(TravelRecord r)
    {
        Tally Firsts(Func<Visit, string?> key) => new(TravelRecord.FirstYears(r.Visits, key).Values.Select(y => (y, 1)));

        var trips = new Tally(r.Trips.Select(t => ((int?)t.Year, 1)));
        var together = new Tally(r.Trips.Where(t => t.Trip.People > 1).Select(t => ((int?)t.Year, 1)));
        var countries = Firsts(v => v.CountryKey);
        var continents = Firsts(v => v.Continent);
        var places = Firsts(v => v.PlaceKey);
        var days = new Tally(r.Days.Select(d => ((int?)d.Year, 1)));
        var months = new Tally(r.Days.GroupBy(d => d.Month).Select(g => ((int?)g.Min(d => d.Year), 1)));
        var km = new Tally(r.Trips.Select(t => ((int?)t.Year, t.Km)));
        var entries = new Tally(r.Memories.Select(m => ((int?)m.Year, m.Entries)));
        var media = new Tally(r.Memories.Select(m => ((int?)m.Year, m.Media)));
        // The second trip to a place is the return.
        var returns = new Tally(r.Visits.Where(v => v.TripId is not null).GroupBy(v => v.PlaceKey)
            .Select(g => g.GroupBy(v => v.TripId).Select(t => t.Min(v => v.Year)).Order().ToList())
            .Where(y => y.Count > 1).Select(y => (y[1], 1)));
        var longest = r.Trips.Select(t => t.Days).DefaultIfEmpty().Max();
        int? LongIn(int target) => r.Trips.Where(t => t.Days >= target).Select(t => (int?)t.Year).Min();

        Achievement Of(Tally tally, string code, string group, string title, string description, int target) => new(code, group, title, description, target, tally.Total, tally.ReachedIn(target));

        return
        [
            Of(trips, "trips-1", "Trips", "First trip", "Finish a trip", 1),
            Of(trips, "trips-5", "Trips", "Five trips", "Finish 5 trips", 5),
            Of(trips, "trips-15", "Trips", "Fifteen trips", "Finish 15 trips", 15),
            Of(trips, "trips-40", "Trips", "Forty trips", "Finish 40 trips", 40),
            Of(together, "together", "Trips", "In good company", "Finish a trip with someone else", 1),
            Of(countries, "countries-3", "Places", "Three countries", "Visit 3 countries", 3),
            Of(countries, "countries-10", "Places", "Ten countries", "Visit 10 countries", 10),
            Of(countries, "countries-25", "Places", "Twenty-five countries", "Visit 25 countries", 25),
            Of(continents, "continents-2", "Places", "Two continents", "Visit places on 2 continents", 2),
            Of(continents, "continents-4", "Places", "Four continents", "Visit places on 4 continents", 4),
            Of(places, "places-10", "Places", "Ten places", "Visit 10 different places", 10),
            Of(places, "places-50", "Places", "Fifty places", "Visit 50 different places", 50),
            Of(returns, "return", "Places", "Back again", "Go back to a place on another trip", 1),
            Of(days, "days-30", "Time and distance", "A month away", "Spend 30 days on trips", 30),
            Of(days, "days-100", "Time and distance", "A hundred days", "Spend 100 days on trips", 100),
            Of(days, "days-365", "Time and distance", "A year away", "Spend 365 days on trips", 365),
            new("long-trip", "Time and distance", "The long way", "Take a trip of 14 days or more", 14, longest, LongIn(14)),
            Of(months, "months-12", "Time and distance", "All year round", "Travel in every month of the calendar", 12),
            Of(km, "km-1000", "Time and distance", "A thousand kilometres", "Cover 1,000 km between places", 1_000),
            Of(km, "km-10000", "Time and distance", "Ten thousand kilometres", "Cover 10,000 km between places", 10_000),
            Of(km, "km-40000", "Time and distance", "Around the Earth", "Cover 40,075 km, the length of the equator", 40_075),
            Of(entries, "entries-1", "Memories", "First page", "Write a journal entry", 1),
            Of(entries, "entries-50", "Memories", "Fifty pages", "Write 50 journal entries", 50),
            Of(media, "media-25", "Memories", "An album’s worth", "Keep 25 photos or videos", 25),
            Of(media, "media-250", "Memories", "A shelf of albums", "Keep 250 photos or videos", 250),
        ];
    }
}
