using Atlas.Modules.Statistics.Domain;
using Atlas.Modules.Statistics.Features;
using Atlas.SharedKernel.Contracts;

namespace Atlas.UnitTests;

public sealed class StatisticsTests
{
    private static readonly CountryRef India = new("IN", "India", "Asia");
    private static readonly CountryRef Japan = new("JP", "Japan", "Asia");
    private static readonly CountryRef Peru = new("PE", "Peru", "South America");
    private static readonly PlaceOrigin Goa = new("goa", "Goa", India);
    private static readonly PlaceOrigin Kyoto = new("kyoto", "Kyoto", Japan);
    private static readonly PlaceOrigin Cusco = new("cusco", "Cusco", Peru);

    private static PastStop Stop(PlaceOrigin p, double? at = 0, DateOnly? on = null) => new(p.Slug, p.Name, p.Country.Name, at, at, on);

    private static PastTrip Trip(string start, int days, params PastStop[] stops) => With(1, start, days, stops);

    private static PastTrip With(int people, string start, int days, params PastStop[] stops)
    {
        var from = DateOnly.Parse(start, System.Globalization.CultureInfo.InvariantCulture);
        return new(Guid.NewGuid(), start, from, from.AddDays(days - 1), people, stops);
    }

    private static TravelRecord Record(PastTrip[] trips, VisitedMark[]? marks = null, MemoryCount[]? memories = null) =>
        TravelRecord.From(
            new(trips, marks ?? [], new[] { Goa, Kyoto, Cusco }.ToDictionary(p => p.Slug), [India, Japan, Peru], memories ?? []),
            (a, b) => Math.Abs(a.Latitude!.Value - b.Latitude!.Value));

    private static StatisticsResponse Describe(PastTrip[] trips, VisitedMark[]? marks = null, MemoryCount[]? memories = null) => StatisticsHandler.Describe(Record(trips, marks, memories), 2026);

    private static Achievement Goal(TravelRecord r, string code) => Achievements.For(r).Single(a => a.Code == code);

    [Fact]
    public void Nothing_yet_counts_as_nothing()
    {
        var s = Describe([]);
        s.Totals.Should().Be(new TravelTotals(0, 0, 0, false, 0, 0, 0, 0, 0));
        s.Years.Should().BeEmpty();
        s.DaysByMonth.Should().Equal(new int[12]);
        s.Achievements.Should().OnlyContain(a => !a.Reached && a.ReachedIn == null).And.OnlyHaveUniqueItems(a => a.Code);
    }

    [Fact]
    public void Overlapping_days_count_once_and_a_trip_over_new_year_splits_only_its_days()
    {
        var s = Describe([Trip("2024-12-30", 4, Stop(Goa, 0), Stop(Kyoto, 1000.4)), Trip("2025-01-02", 3, Stop(Kyoto, 0), Stop(Goa, 10.4))]);
        s.Totals.Days.Should().Be(6, "2 January is on both trips");
        s.Totals.Km.Should().Be(1010);
        s.Years.Select(y => (y.Year, y.Trips, y.Days, y.Km)).Should().Equal((2025, 1, 4, 10), (2024, 1, 2, 1000));
        s.DaysByMonth[11].Should().Be(2);
        s.DaysByMonth.Sum().Should().Be(6);
    }

    [Fact]
    public void Typed_places_and_countries_are_recognised_without_making_things_up()
    {
        var typed = Trip("2023-05-01", 2,
            new(null, "Hampi", " india ", null, null, null), new(null, "hampi", "INDIA", null, null, null),
            new(null, "Thimphu", "Bhutan", 1, 1, null), new(null, "Somewhere", null, 4, 4, null), new("closed", "Old place", "Peru", null, null, null));
        var s = Describe([typed]);
        s.Totals.Places.Should().Be(4);
        s.Totals.Km.Should().Be(3);
        s.Totals.KmIsPartial.Should().BeTrue();
        s.Countries.Should().BeEquivalentTo([new TravelCountry(null, "Bhutan", null, 1, 1, 2023), new TravelCountry("IN", "India", "Asia", 1, 1, 2023), new TravelCountry("PE", "Peru", "South America", 1, 1, 2023)]);
        s.Totals.Continents.Should().Be(2, "Bhutan isn't in this catalogue, so its continent isn't guessed");
    }

    [Fact]
    public void Marked_places_join_the_trips_and_the_earliest_known_year_counts_as_the_first()
    {
        var s = Describe([Trip("2024-03-01", 5, Stop(Kyoto))], [new(Kyoto, 2019), new(Goa, null), new(Cusco, 2020)]);
        s.Totals.Places.Should().Be(3);
        s.Countries.Single(c => c.Code == "JP").FirstYear.Should().Be(2019);
        s.Countries.Single(c => c.Code == "IN").FirstYear.Should().BeNull();
        s.Years.Select(y => (y.Year, string.Join(',', y.NewCountries), y.Trips)).Should().Equal((2024, "", 1), (2020, "Peru", 0), (2019, "Japan", 0));
    }

    [Fact]
    public void Achievements_know_when_only_if_the_years_are_known()
    {
        var dated = Record([Trip("2021-01-01", 3, Stop(Goa)), Trip("2022-01-01", 3, Stop(Kyoto))], [new(Cusco, 2025)]);
        Goal(dated, "countries-3").Should().Match<Achievement>(a => a.Reached && a.ReachedIn == 2025 && a.Value == 3);
        Goal(dated, "trips-1").ReachedIn.Should().Be(2021);
        Goal(dated, "continents-2").ReachedIn.Should().Be(2025);
        var undated = Record([Trip("2021-01-01", 3, Stop(Goa)), Trip("2022-01-01", 3, Stop(Kyoto))], [new(Cusco, null)]);
        Goal(undated, "countries-3").Should().Match<Achievement>(a => a.Reached && a.ReachedIn == null);
    }

    [Fact]
    public void Special_goals_need_what_they_say()
    {
        var twiceOnOneTrip = Record([Trip("2021-01-01", 13, Stop(Goa), Stop(Kyoto), Stop(Goa))]);
        Goal(twiceOnOneTrip, "return").Reached.Should().BeFalse();
        Goal(twiceOnOneTrip, "long-trip").Should().Match<Achievement>(a => !a.Reached && a.Value == 13);
        Goal(twiceOnOneTrip, "together").Reached.Should().BeFalse();
        var more = Record([Trip("2021-01-01", 13, Stop(Goa)), With(2, "2023-01-01", 14, Stop(Goa)), Trip("2024-01-01", 60, Stop(Goa))]);
        Goal(more, "return").ReachedIn.Should().Be(2023);
        Goal(more, "long-trip").Should().Match<Achievement>(a => a.ReachedIn == 2023 && a.Value == 60);
        Goal(more, "together").ReachedIn.Should().Be(2023);
        Goal(Record([.. Enumerable.Range(1, 12).Select(m => Trip($"{2010 + m}-{m:00}-05", 1))]), "months-12").ReachedIn.Should().Be(2022);
    }

    [Fact]
    public void Totals_are_always_the_sum_of_the_years()
    {
        var random = new Random(12);
        for (var run = 0; run < 200; run++)
        {
            PlaceOrigin[] all = [Goa, Kyoto, Cusco];
            var trips = Enumerable.Range(0, random.Next(12)).Select(_ => Trip($"{random.Next(2015, 2026)}-{random.Next(1, 13):00}-{random.Next(1, 29):00}", random.Next(1, 40), [.. Enumerable.Range(0, random.Next(5)).Select(_ => Stop(all[random.Next(3)], random.NextDouble() * 900))])).ToArray();
            var memories = Enumerable.Range(2015, 5).Select(y => new MemoryCount(y, random.Next(9), random.Next(9))).ToArray();
            var s = Describe(trips, [], memories);
            (s.Years.Sum(y => y.Trips), s.Years.Sum(y => y.Days), s.Years.Sum(y => y.Km), s.Years.Sum(y => y.Entries), s.Years.Sum(y => y.Media)).Should().Be((s.Totals.Trips, s.Totals.Days, s.Totals.Km, s.Totals.Entries, s.Totals.Media));
            s.Years.Sum(y => y.NewCountries.Count).Should().Be(s.Totals.Countries);
            s.DaysByMonth.Sum().Should().Be(s.Totals.Days);
            s.Trips.Sum(t => t.Km).Should().Be(s.Totals.Km);
        }
    }
}
