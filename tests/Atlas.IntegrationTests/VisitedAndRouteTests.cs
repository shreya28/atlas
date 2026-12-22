using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atlas.Modules.Destinations.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public sealed class VisitedAndRouteTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static List<string?> Slugs(JsonElement list) => [.. list.EnumerateArray().Select(v => v.GetProperty("place").GetProperty("slug").GetString())];

    [Fact]
    public async Task Guests_cannot_mark_places_or_see_routes()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        (await guest.PutAsync("/api/v1/me/visited-places/kyoto", new { year = 2020 })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetAsync("/api/v1/me/visited-places")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetAsync($"/api/v1/me/collections/{Guid.NewGuid()}/route")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetJsonAsync("/api/v1/destinations/kyoto")).GetProperty("visited").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Visited_places_keep_an_optional_year_and_stay_private()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (ravi, _, _) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");

        (await asha.PutAsync("/api/v1/me/visited-places/jaipur", new { year = 2019 })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.PutAsync("/api/v1/me/visited-places/goa", new { year = (int?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.PutAsync("/api/v1/me/visited-places/kyoto", new { year = 2023 })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        // Most recent year first, undated last.
        var list = await asha.GetJsonAsync("/api/v1/me/visited-places");
        Slugs(list).Should().Equal("kyoto", "jaipur", "goa");
        list[2].GetProperty("year").ValueKind.Should().Be(JsonValueKind.Null);

        // Marking again replaces the year, and does not duplicate.
        (await asha.PutAsync("/api/v1/me/visited-places/JAIPUR", new { year = 2024 })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Slugs(await asha.GetJsonAsync("/api/v1/me/visited-places")).Should().Equal("jaipur", "kyoto", "goa");
        (await asha.GetJsonAsync("/api/v1/destinations/jaipur")).GetProperty("visited").GetProperty("year").GetInt32().Should().Be(2024);

        // Isolation: Ravi sees nothing, and his delete does not touch Asha's record.
        (await ravi.GetJsonAsync("/api/v1/me/visited-places")).GetArrayLength().Should().Be(0);
        (await ravi.GetJsonAsync("/api/v1/destinations/jaipur")).GetProperty("visited").ValueKind.Should().Be(JsonValueKind.Null);
        (await ravi.SendAsync(HttpMethod.Delete, "/api/v1/me/visited-places/jaipur")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetJsonAsync("/api/v1/me/visited-places")).GetArrayLength().Should().Be(3);

        (await asha.SendAsync(HttpMethod.Delete, "/api/v1/me/visited-places/goa")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Delete, "/api/v1/me/visited-places/goa")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Slugs(await asha.GetJsonAsync("/api/v1/me/visited-places")).Should().Equal("jaipur", "kyoto");
    }

    [Theory]
    [InlineData(1899)]
    [InlineData(3000)]
    public async Task A_visit_year_must_be_plausible(int year)
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await asha.PutAsync("/api/v1/me/visited-places/jaipur", new { year });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.PutAsync("/api/v1/me/visited-places/jaipur", new { year = DateTime.UtcNow.Year })).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Marking_an_unknown_place_is_not_found()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await asha.PutAsync("/api/v1/me/visited-places/atlantis", new { year = 2020 });
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.ErrorCodeAsync()).Should().Be("destinations.not_found");
    }

    [Fact]
    public async Task A_collection_route_follows_the_saved_order_with_true_leg_distances()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var created = await asha.PostAsync("/api/v1/me/collections", new { name = "Golden triangle and beyond" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var empty = await asha.GetJsonAsync($"/api/v1/me/collections/{id}/route");
        empty.GetProperty("stops").GetArrayLength().Should().Be(0);
        empty.GetProperty("totalKm").GetDouble().Should().Be(0);

        foreach (var slug in new[] { "delhi", "jaipur", "udaipur" })
        {
            (await asha.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/{slug}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        }

        var route = await asha.GetJsonAsync($"/api/v1/me/collections/{id}/route");
        route.GetProperty("name").GetString().Should().Be("Golden triangle and beyond");
        var stops = route.GetProperty("stops").EnumerateArray().ToList();
        stops.Select(s => s.GetProperty("slug").GetString()).Should().Equal("delhi", "jaipur", "udaipur");
        stops[0].GetProperty("legKm").ValueKind.Should().Be(JsonValueKind.Null);

        double total = 0;
        for (var i = 1; i < stops.Count; i++)
        {
            var reference = Vincenty(stops[i - 1], stops[i]);
            var leg = stops[i].GetProperty("legKm").GetDouble();
            leg.Should().BeApproximately(reference, 0.06);
            total += leg;
        }

        // Delhi–Jaipur is roughly 240 km and Jaipur–Udaipur roughly 330 km in a straight line.
        stops[1].GetProperty("legKm").GetDouble().Should().BeInRange(220, 260);
        stops[2].GetProperty("legKm").GetDouble().Should().BeInRange(300, 360);
        route.GetProperty("totalKm").GetDouble().Should().BeApproximately(total, 0.11);
    }

    [Fact]
    public async Task Another_persons_route_is_not_found()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (ravi, _, _) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");
        var created = await asha.PostAsync("/api/v1/me/collections", new { name = "Private" });
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        var response = await ravi.GetAsync($"/api/v1/me/collections/{id}/route");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.ErrorCodeAsync()).Should().Be("collections.not_found");
    }

    [Fact]
    public async Task Visited_places_are_exported_and_erased_with_the_account()
    {
        var (asha, _, userId) = await TestUsers.SignedInAsync(factory);
        (await asha.PutAsync("/api/v1/me/visited-places/hampi", new { year = 2018 })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var export = await asha.GetJsonAsync("/api/v1/me/export");
        var visited = export.GetProperty("savedInOtherAreas").GetProperty("bucketList").GetProperty("visitedPlaces");
        visited.GetArrayLength().Should().Be(1);
        visited[0].GetProperty("slug").GetString().Should().Be("hampi");
        visited[0].GetProperty("year").GetInt32().Should().Be(2018);

        (await asha.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DestinationsDbContext>();
        (await db.VisitedPlaces.CountAsync(v => v.UserId == userId, Ct)).Should().Be(0);
    }

    private static double Vincenty(JsonElement from, JsonElement to) =>
        MapTestsReference.Vincenty(from.GetProperty("latitude").GetDouble(), from.GetProperty("longitude").GetDouble(),
            to.GetProperty("latitude").GetDouble(), to.GetProperty("longitude").GetDouble());
}
