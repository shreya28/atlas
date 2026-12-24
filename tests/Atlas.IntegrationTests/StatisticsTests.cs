using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atlas.Modules.Trips.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

/// <summary>Statistics (M12) against the source records, recounted here in SQL that shares no code with the module.</summary>
public sealed class StatisticsTests(AtlasApiFactory factory)
{
    private const string Url = "/api/v1/statistics";
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<Guid> TripAsync(ApiClient client, DateOnly start, int days, params string[] places)
    {
        var response = await client.PostAsync("/api/v1/trips", new { title = $"Trip {D(start)}", startDate = D(start), endDate = D(start.AddDays(days - 1)), currency = "INR", places });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static int Total(JsonElement s, string name) => s.GetProperty("totals").GetProperty(name).GetInt32();

    private sealed record Recount(int Trips, int Days, double Km, int Countries, int Places);

    private async Task<Recount> RecountAsync(Guid userId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>().Database;
        return await db.SqlQuery<Recount>($"""
            WITH mine AS (
              SELECT t.* FROM trips.trips t JOIN trips.trip_members m ON m.trip_id = t.id
              WHERE m.user_id = {userId} AND t.status <> 'Cancelled' AND t.end_date < (now() AT TIME ZONE t.time_zone)::date),
            legs AS (
              SELECT ST_Distance(ST_MakePoint(s.longitude, s.latitude)::geography,
                lag(ST_MakePoint(s.longitude, s.latitude)::geography) OVER (PARTITION BY s.trip_id ORDER BY s.position)) / 1000 AS km
              FROM trips.trip_stops s JOIN mine ON mine.id = s.trip_id),
            seen AS (
              SELECT d.slug, d.country_code FROM trips.trip_stops s JOIN mine ON mine.id = s.trip_id JOIN destinations.destinations d ON d.slug = s.destination_slug
              UNION SELECT d.slug, d.country_code FROM destinations.visited_places v JOIN destinations.destinations d ON d.id = v.destination_id WHERE v.user_id = {userId})
            SELECT (SELECT count(*) FROM mine)::int AS trips,
              (SELECT count(DISTINCT day) FROM mine, generate_series(start_date, end_date, interval '1 day') day)::int AS days,
              coalesce((SELECT sum(km) FROM legs), 0)::float8 AS km,
              (SELECT count(DISTINCT country_code) FROM seen)::int AS countries,
              (SELECT count(*) FROM seen)::int AS places
            """).SingleAsync(Ct);
    }

    [Fact]
    public async Task The_numbers_agree_with_the_source_records()
    {
        var (client, _, userId) = await TestUsers.SignedInAsync(factory);
        string[] slugs;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            slugs = await scope.ServiceProvider.GetRequiredService<Atlas.Modules.Destinations.Persistence.DestinationsDbContext>().Destinations.OrderBy(d => d.Slug).Select(d => d.Slug).ToArrayAsync(Ct);
        }

        var random = new Random(7);
        for (var i = 0; i < 25; i++)
        {
            await TripAsync(client, new DateOnly(2018, 1, 1).AddDays(random.Next(2800)), random.Next(1, 25), [.. random.GetItems(slugs, random.Next(1, 6)).Distinct()]);
        }

        foreach (var slug in random.GetItems(slugs, 8).Distinct()) await client.PutAsync($"/api/v1/me/visited-places/{slug}", new { year = random.Next(2) == 0 ? (int?)null : random.Next(1990, 2025) });

        var s = await client.GetJsonAsync(Url);
        var truth = await RecountAsync(userId);
        (Total(s, "trips"), Total(s, "days"), Total(s, "countries"), Total(s, "places")).Should().Be((truth.Trips, truth.Days, truth.Countries, truth.Places));
        truth.Trips.Should().Be(25);
        ((double)Total(s, "km")).Should().BeApproximately(truth.Km, (truth.Km * 0.006) + 25, "PostGIS measures on the ellipsoid, Atlas on a sphere");
        s.GetProperty("years").EnumerateArray().Sum(y => y.GetProperty("days").GetInt32()).Should().Be(truth.Days);
    }

    [Fact]
    public async Task Only_finished_trips_that_happened_count()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        await TripAsync(client, Today.AddDays(-2), 10, "goa");
        await TripAsync(client, Today.AddDays(40), 5, "kyoto");
        var cancelled = await TripAsync(client, new(2023, 2, 1), 5, "udaipur");
        var trip = await client.GetJsonAsync($"/api/v1/trips/{cancelled}");
        (await client.PutAsync($"/api/v1/trips/{cancelled}", new { title = "Called off", startDate = "2023-02-01", endDate = "2023-02-05", timeZone = "Asia/Kolkata", currency = "INR", status = "cancelled", version = trip.GetProperty("version").GetUInt32() })).IsSuccessStatusCode.Should().BeTrue();
        (await client.GetJsonAsync($"/api/v1/trips/{cancelled}")).GetProperty("status").GetString().Should().Be("Cancelled");
        Total(await client.GetJsonAsync(Url), "trips").Should().Be(0);

        var past = await TripAsync(client, new(2023, 5, 1), 3, "jaipur");
        var s = await client.GetJsonAsync(Url);
        (Total(s, "trips"), Total(s, "countries")).Should().Be((1, 1));
        s.GetProperty("achievements").EnumerateArray().Single(a => a.GetProperty("code").GetString() == "trips-1").GetProperty("reachedIn").GetInt32().Should().Be(2023);

        await client.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{past}");
        s = await client.GetJsonAsync(Url);
        Total(s, "trips").Should().Be(0);
        s.GetProperty("achievements").EnumerateArray().Should().OnlyContain(a => !a.GetProperty("reached").GetBoolean());
    }

    [Fact]
    public async Task Everyone_on_a_trip_counts_it_and_nobody_else_does()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (_, _, raviId) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");
        var (ravi, raviEmail, _) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");
        var trip = await TripAsync(asha, new(2024, 3, 1), 4, "goa", "jaipur");
        var invited = await asha.PostAsync($"/api/v1/trips/{trip}/invitations", new { email = raviEmail, role = "Viewer" });
        var invitation = (await invited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        Total(await ravi.GetJsonAsync(Url), "trips").Should().Be(0);
        (await ravi.PostAsync($"/api/v1/trips/invitations/{invitation}/accept")).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var person in new[] { asha, ravi })
        {
            var s = await person.GetJsonAsync(Url);
            Total(s, "trips").Should().Be(1);
            s.GetProperty("achievements").EnumerateArray().Single(a => a.GetProperty("code").GetString() == "together").GetProperty("reached").GetBoolean().Should().BeTrue();
        }

        (await RecountAsync(raviId)).Trips.Should().Be(0);
        (await (await TestUsers.AnonymousAsync(factory)).GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Memories_count_for_the_year_they_are_from_and_only_for_whoever_made_them()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var created = await client.PostAsync("/api/v1/journals", new { title = "Notes", visibility = "private" });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var journal = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        foreach (var date in new[] { "2022-04-01", "2022-04-02", "2024-01-01" })
        {
            var entry = await client.PostAsync($"/api/v1/journals/{journal}/entries", new { title = "Day", body = "Words", date });
            entry.IsSuccessStatusCode.Should().BeTrue(await entry.Content.ReadAsStringAsync(Ct));
        }

        var s = await client.GetJsonAsync(Url);
        Total(s, "entries").Should().Be(3);
        s.GetProperty("years").EnumerateArray().Select(y => (y.GetProperty("year").GetInt32(), y.GetProperty("entries").GetInt32())).Should().Equal((2024, 1), (2022, 2));
        var (other, _, _) = await TestUsers.SignedInAsync(factory);
        Total(await other.GetJsonAsync(Url), "entries").Should().Be(0);
    }
}
