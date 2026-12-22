using System.Net;
using System.Text.Json;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public sealed class MapTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static double Vincenty(double lat1, double lon1, double lat2, double lon2) => MapTestsReference.Vincenty(lat1, lon1, lat2, lon2);

    [Fact]
    public void The_reference_formula_reproduces_a_published_geodesic()
    {
        // Flinders Peak to Buninyong: 54 972.271 m on the GRS 80/WGS 84 ellipsoid (Vincenty 1975, the standard test case).
        Vincenty(-(37 + (57 / 60.0) + (3.72030 / 3600)), 144 + (25 / 60.0) + (29.52440 / 3600), -(37 + (39 / 60.0) + (10.15610 / 3600)), 143 + (55 / 60.0) + (35.38390 / 3600))
            .Should().BeApproximately(54.972271, 0.001);
    }

    [Fact]
    public async Task Sights_are_seeded_once_and_reseeding_changes_nothing()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DestinationsDbContext>();
        var before = await db.Attractions.AsNoTracking().ToDictionaryAsync(a => a.WikidataId, a => a.UpdatedAt, Ct);
        before.Should().HaveCountGreaterThan(300);

        await scope.ServiceProvider.GetRequiredService<CatalogueSeeder>().SeedAsync(Ct);

        (await db.Attractions.AsNoTracking().ToDictionaryAsync(a => a.WikidataId, a => a.UpdatedAt, Ct)).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Sights_near_a_place_respect_the_radius_exactly_and_report_true_distances()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        var jaipur = (await guest.GetJsonAsync("/api/v1/destinations/jaipur")).GetProperty("place");
        var (lat, lon) = (jaipur.GetProperty("latitude").GetDouble(), jaipur.GetProperty("longitude").GetDouble());

        var list = await guest.GetJsonAsync("/api/v1/destinations/jaipur/attractions?radiusKm=50");
        list.GetProperty("radiusKm").GetDouble().Should().Be(50);
        list.GetProperty("source").GetProperty("licence").GetString().Should().Be("CC0 1.0");
        var sights = list.GetProperty("sights").EnumerateArray().ToList();
        sights.Should().HaveCountGreaterThan(3);

        var distances = sights.Select(s => s.GetProperty("distanceKm").GetDouble()).ToList();
        distances.Should().BeInAscendingOrder().And.OnlyContain(d => d <= 50);
        foreach (var s in sights)
        {
            var reference = Vincenty(lat, lon, s.GetProperty("latitude").GetDouble(), s.GetProperty("longitude").GetDouble());
            s.GetProperty("distanceKm").GetDouble().Should().BeApproximately(reference, 0.02, s.GetProperty("name").GetString());
            s.GetProperty("wikidataUrl").GetString().Should().MatchRegex(@"^https://www\.wikidata\.org/wiki/Q\d+$");
        }

        // The farthest sight sits on the boundary: just inside the radius it is listed, just outside it is not.
        var farthest = sights[^1];
        var name = farthest.GetProperty("name").GetString();
        var d = farthest.GetProperty("distanceKm").GetDouble();
        d.Should().BeGreaterThan(0.2);
        static List<string?> Names(JsonElement e) => [.. e.GetProperty("sights").EnumerateArray().Select(s => s.GetProperty("name").GetString())];
        Names(await guest.GetJsonAsync($"/api/v1/destinations/jaipur/attractions?radiusKm={(d + 0.05).ToString(System.Globalization.CultureInfo.InvariantCulture)}")).Should().Contain(name);
        Names(await guest.GetJsonAsync($"/api/v1/destinations/jaipur/attractions?radiusKm={(d - 0.05).ToString(System.Globalization.CultureInfo.InvariantCulture)}")).Should().NotContain(name);
    }

    [Theory]
    [InlineData("/api/v1/destinations/jaipur/attractions?radiusKm=0")]
    [InlineData("/api/v1/destinations/jaipur/attractions?radiusKm=51")]
    [InlineData("/api/v1/map/near?lon=77")]
    [InlineData("/api/v1/map/near?lat=91&lon=0")]
    [InlineData("/api/v1/map/near?lat=10&lon=181")]
    [InlineData("/api/v1/map/near?lat=10&lon=10&radiusKm=501")]
    [InlineData("/api/v1/map/places?budget=9")]
    [InlineData("/api/v1/map/places?style=sleeping")]
    public async Task Invalid_map_requests_are_refused(string url)
    {
        (await (await TestUsers.AnonymousAsync(factory)).GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Sights_of_an_unknown_place_are_not_found()
    {
        (await (await TestUsers.AnonymousAsync(factory)).GetAsync("/api/v1/destinations/atlantis/attractions")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_map_gets_the_whole_catalogue_in_a_small_payload_and_honours_filters()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        var response = await guest.GetAsync("/api/v1/map/places");
        var body = await response.Content.ReadAsByteArrayAsync(Ct);
        body.Length.Should().BeLessThan(16 * 1024, "the map loads every place at once");
        var all = JsonDocument.Parse(body).RootElement;
        all.GetProperty("total").GetInt32().Should().Be(67);
        all.GetProperty("places")[0].EnumerateObject().Select(p => p.Name).Should().Equal("slug", "name", "kind", "countryCode", "budgetLevel", "latitude", "longitude");

        var asia = await guest.GetJsonAsync("/api/v1/map/places?continent=Asia&budget=1&style=food");
        var search = await guest.GetJsonAsync("/api/v1/destinations?continent=Asia&budget=1&style=food&limit=60");
        asia.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("slug").GetString())
            .Should().BeEquivalentTo(search.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("slug").GetString()));
    }

    [Fact]
    public async Task Near_a_point_finds_places_and_sights_within_the_radius_only()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        var kyoto = (await guest.GetJsonAsync("/api/v1/destinations/kyoto")).GetProperty("place");
        var tokyo = (await guest.GetJsonAsync("/api/v1/destinations/tokyo")).GetProperty("place");
        var (lat, lon) = (kyoto.GetProperty("latitude").GetDouble(), kyoto.GetProperty("longitude").GetDouble());
        var apart = Vincenty(lat, lon, tokyo.GetProperty("latitude").GetDouble(), tokyo.GetProperty("longitude").GetDouble());
        string Url(double radius) => FormattableString.Invariant($"/api/v1/map/near?lat={lat}&lon={lon}&radiusKm={radius}");

        var wide = await guest.GetJsonAsync(Url(Math.Ceiling(apart) + 1));
        var places = wide.GetProperty("places").EnumerateArray().ToList();
        places[0].GetProperty("place").GetProperty("slug").GetString().Should().Be("kyoto");
        places[0].GetProperty("distanceKm").GetDouble().Should().Be(0);
        var toTokyo = places.Single(p => p.GetProperty("place").GetProperty("slug").GetString() == "tokyo").GetProperty("distanceKm").GetDouble();
        toTokyo.Should().BeApproximately(apart, 0.1);
        wide.GetProperty("sights").EnumerateArray().Select(s => s.GetProperty("distanceKm").GetDouble()).Should().BeInAscendingOrder();

        var narrow = await guest.GetJsonAsync(Url(Math.Floor(apart) - 1));
        narrow.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("place").GetProperty("slug").GetString()).Should().Contain("kyoto").And.NotContain("tokyo");
    }

    [Fact]
    public async Task The_attraction_radius_query_uses_the_spatial_index()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DestinationsDbContext>();
        await db.Database.OpenConnectionAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("SET enable_seqscan = off", Ct);
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            EXPLAIN SELECT a.id FROM destinations.attractions a
            WHERE ST_DWithin(a.location, 'SRID=4326;POINT(75.82 26.92)'::geography, 25000)
            """;
        var plan = new List<string>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            plan.Add(reader.GetString(0));
        }

        string.Join('\n', plan).Should().Contain("ix_attractions_location");
    }
}

internal static class MapTestsReference
{
    /// <summary>
    /// Geodesic distance on the WGS 84 ellipsoid (Vincenty's inverse formula), in km. Written here, independently of
    /// PostGIS, so the API's distances are checked against a reference rather than against themselves.
    /// </summary>
    public static double Vincenty(double lat1, double lon1, double lat2, double lon2)
    {
        const double a = 6378137.0, f = 1 / 298.257223563, b = (1 - f) * a;
        static double Rad(double d) => d * Math.PI / 180;
        var l = Rad(lon2 - lon1);
        var u1 = Math.Atan((1 - f) * Math.Tan(Rad(lat1)));
        var u2 = Math.Atan((1 - f) * Math.Tan(Rad(lat2)));
        double sinU1 = Math.Sin(u1), cosU1 = Math.Cos(u1), sinU2 = Math.Sin(u2), cosU2 = Math.Cos(u2);
        double lambda = l, sinSigma, cosSigma, sigma, cosSqAlpha, cos2SigmaM;
        var iterations = 0;
        while (true)
        {
            double sinLambda = Math.Sin(lambda), cosLambda = Math.Cos(lambda);
            sinSigma = Math.Sqrt(Math.Pow(cosU2 * sinLambda, 2) + Math.Pow((cosU1 * sinU2) - (sinU1 * cosU2 * cosLambda), 2));
            if (sinSigma == 0)
            {
                return 0;
            }

            cosSigma = (sinU1 * sinU2) + (cosU1 * cosU2 * cosLambda);
            sigma = Math.Atan2(sinSigma, cosSigma);
            var sinAlpha = cosU1 * cosU2 * sinLambda / sinSigma;
            cosSqAlpha = 1 - (sinAlpha * sinAlpha);
            cos2SigmaM = cosSqAlpha == 0 ? 0 : cosSigma - (2 * sinU1 * sinU2 / cosSqAlpha);
            var c = f / 16 * cosSqAlpha * (4 + (f * (4 - (3 * cosSqAlpha))));
            var previous = lambda;
            lambda = l + ((1 - c) * f * sinAlpha * (sigma + (c * sinSigma * (cos2SigmaM + (c * cosSigma * (-1 + (2 * cos2SigmaM * cos2SigmaM)))))));
            if (Math.Abs(lambda - previous) < 1e-12 || ++iterations > 200)
            {
                break;
            }
        }

        var uSq = cosSqAlpha * ((a * a) - (b * b)) / (b * b);
        var bigA = 1 + (uSq / 16384 * (4096 + (uSq * (-768 + (uSq * (320 - (175 * uSq)))))));
        var bigB = uSq / 1024 * (256 + (uSq * (-128 + (uSq * (74 - (47 * uSq))))));
        var deltaSigma = bigB * sinSigma * (cos2SigmaM + (bigB / 4 * ((cosSigma * (-1 + (2 * cos2SigmaM * cos2SigmaM)))
            - (bigB / 6 * cos2SigmaM * (-3 + (4 * sinSigma * sinSigma)) * (-3 + (4 * cos2SigmaM * cos2SigmaM))))));
        return b * bigA * (sigma - deltaSigma) / 1000;
    }
}
