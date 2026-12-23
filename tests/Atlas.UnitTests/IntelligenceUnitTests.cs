using Atlas.Modules.TravelIntelligence.Features;
using Atlas.Modules.TravelIntelligence.Notices;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.Modules.TravelIntelligence.Weather;
using Atlas.SharedKernel.Contracts;

namespace Atlas.UnitTests;

public class IntelligenceUnitTests
{
    [Fact]
    public void Days_without_a_temperature_are_left_out_and_a_missing_chance_of_rain_stays_missing()
    {
        const string Json = """
            {"timezone":"Asia/Tokyo","daily":{"time":["2026-12-23","2026-12-24","2026-12-25"],"weather_code":[61,3,null],"temperature_2m_max":[9.4,8,null],"temperature_2m_min":[1.2,-2,null],
            "precipitation_sum":[4.2,0,null],"precipitation_probability_max":[80,null,null],"wind_speed_10m_max":[14,9,null],"sunrise":["2026-12-23T06:47","2026-12-24T06:47","2026-12-25T06:48"],"sunset":["2026-12-23T16:32","2026-12-24T16:32","2026-12-25T16:33"]}}
            """;
        var (zone, days) = OpenMeteo.Parse(Json).Single();
        zone.Should().Be("Asia/Tokyo");
        days.Should().Equal(
            new ForecastDay(new(2026, 12, 23), 61, 9.4, 1.2, 4.2, 80, 14, new(6, 47), new(16, 32)),
            new ForecastDay(new(2026, 12, 24), 3, 8, -2, 0, null, 9, new(6, 47), new(16, 32)));
        OpenMeteo.Parse($"[{Json},{Json}]").Should().HaveCount(2);
    }

    [Theory]
    [InlineData(15.49, 73.83, 26.91, 75.79, 1287)] // Panaji to Jaipur
    [InlineData(64.15, -21.94, -33.92, 18.42, 11453)] // across the equator
    [InlineData(-17.71, 178.06, -13.83, -171.76, 1163)] // across the date line
    public void Distances_follow_the_globe(double lat1, double lon1, double lat2, double lon2, double km) =>
        TravelEstimates.DistanceKm(lat1, lon1, lat2, lon2).Should().BeApproximately(km, km * 0.01);

    [Fact]
    public void Estimates_are_ranges_and_only_where_they_make_sense()
    {
        TravelEstimates.ByRoad(150).Should().Be(new HourRange(2.5, 5));
        TravelEstimates.ByRoad(601).Should().BeNull();
        TravelEstimates.ByRoad(0.4).Should().BeNull();
        TravelEstimates.ByAir(150).Should().BeNull();
        TravelEstimates.ByAir(1290).Should().Be(new HourRange(2, 2.5));
        for (var km = 1.0; km < 20000; km *= 1.3)
        {
            foreach (var range in new[] { TravelEstimates.ByRoad(km), TravelEstimates.ByAir(km) }.OfType<HourRange>())
            {
                range.From.Should().BePositive().And.BeLessThanOrEqualTo(range.To);
            }
        }
    }

    [Fact]
    public void A_notice_speaks_only_of_the_days_of_the_trip()
    {
        var trip = new TripStart(Guid.NewGuid(), "Kyoto", new(2026, 12, 24), new(2026, 12, 24), [], "kyoto");
        ForecastDay Day(int day, int? chance) => new(new(2026, 12, day), 3, 8.5, -2.5, 0, chance, 9, null, null);
        Forecast With(params ForecastDay[] days) => new() { PlaceSlug = "kyoto", TimeZone = "Asia/Tokyo", Days = days };
        WeatherNotices.Text(trip, "Kyoto", With(Day(23, 90), Day(24, 20), Day(25, 90))).Should().Be("“Kyoto” starts on 24 December. Forecast for Kyoto: -3 to 9 °C, rain is unlikely.");
        WeatherNotices.Text(trip, "Kyoto", With(Day(24, 50))).Should().EndWith("rain is likely.");
        WeatherNotices.Text(trip, "Kyoto", With(Day(23, 90))).Should().BeNull();
    }
}
