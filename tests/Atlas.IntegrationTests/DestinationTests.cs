using System.Net;
using System.Text.Json;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public sealed class DestinationTests(AtlasApiFactory factory)
{
    private const int CatalogueSize = 67;

    private async Task<JsonElement> Search(string query, ApiClient? client = null)
    {
        client ??= await TestUsers.AnonymousAsync(factory);
        return await client.GetJsonAsync("/api/v1/destinations" + query);
    }

    private static List<string> Slugs(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("slug").GetString()!)];

    [Fact]
    public async Task The_whole_catalogue_is_seeded_with_its_filters()
    {
        var filters = await (await TestUsers.AnonymousAsync(factory)).GetJsonAsync("/api/v1/destinations/filters");
        filters.GetProperty("total").GetInt32().Should().Be(CatalogueSize);
        filters.GetProperty("continents").EnumerateArray().Select(c => c.GetString()).Should().Contain(["Asia", "Europe", "Africa", "North America", "South America", "Oceania"]);
        filters.GetProperty("countries").EnumerateArray().Single(c => c.GetProperty("code").GetString() == "IN").GetProperty("places").GetInt32().Should().Be(20);
    }

    [Fact]
    public async Task Seeding_again_changes_nothing()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DestinationsDbContext>();
        var before = await db.Destinations.AsNoTracking().ToDictionaryAsync(d => d.Slug, d => d.UpdatedAt, TestContext.Current.CancellationToken);

        (await scope.ServiceProvider.GetRequiredService<CatalogueSeeder>().SeedAsync(TestContext.Current.CancellationToken)).Should().Be(CatalogueSize);

        var after = await db.Destinations.AsNoTracking().ToDictionaryAsync(d => d.Slug, d => d.UpdatedAt, TestContext.Current.CancellationToken);
        after.Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("kyto", "kyoto")]                // typo
    [InlineData("reykjavik", "reykjavik")]       // no accent typed, "Reykjavík" stored
    [InlineData("Hoi An", "hoi-an")]             // "Hội An"
    [InlineData("barc", "barcelona")]            // prefix, as typed in the search box
    [InlineData("new york", "new-york")]
    [InlineData("tea estates", "munnar")]        // words from the summary
    public async Task Search_finds_places_with_typos_accents_and_prefixes(string text, string expectedFirst)
    {
        var page = await Search("?q=" + Uri.EscapeDataString(text));
        Slugs(page).Should().NotBeEmpty().And.Subject.First().Should().Be(expectedFirst);
    }

    [Fact]
    public async Task Search_matches_country_and_continent_names()
    {
        Slugs(await Search("?q=japan")).Should().BeEquivalentTo(["kyoto", "tokyo"]);
        Slugs(await Search("?q=oceania")).Should().BeEquivalentTo(["sydney", "melbourne", "queenstown"]);
    }

    [Fact]
    public async Task Search_with_nothing_matching_is_an_empty_page()
    {
        var page = await Search("?q=" + Uri.EscapeDataString("zzqx % _ ' ; drop"));
        page.GetProperty("total").GetInt32().Should().Be(0);
        page.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task Filters_narrow_results_and_every_result_matches_them()
    {
        var page = await Search("?budget=1&style=culture&style=food&month=12&continent=Asia&limit=60");
        var items = page.GetProperty("items").EnumerateArray().ToList();
        items.Should().NotBeEmpty();
        page.GetProperty("total").GetInt32().Should().Be(items.Count);
        foreach (var item in items)
        {
            item.GetProperty("budgetLevel").GetInt32().Should().BeLessThanOrEqualTo(1);
            item.GetProperty("styles").EnumerateArray().Select(s => s.GetString()).Should().Contain(["culture", "food"]);
            item.GetProperty("bestMonths").EnumerateArray().Select(m => m.GetInt32()).Should().Contain(12);
            item.GetProperty("continent").GetString().Should().Be("Asia");
        }

        Slugs(await Search("?country=in&limit=60")).Should().HaveCount(20);
    }

    [Theory]
    [InlineData("name")]
    [InlineData("budget")]
    public async Task Keyset_paging_returns_every_place_once_in_order(string sort)
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var seen = new List<JsonElement>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await client.GetJsonAsync($"/api/v1/destinations?sort={sort}&limit=10" + (cursor is null ? string.Empty : "&cursor=" + cursor));
            page.GetProperty("total").GetInt32().Should().Be(CatalogueSize);
            seen.AddRange(page.GetProperty("items").EnumerateArray());
            cursor = page.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null && pages < 20);

        var slugs = seen.Select(i => i.GetProperty("slug").GetString()).ToList();
        slugs.Should().HaveCount(CatalogueSize).And.OnlyHaveUniqueItems();
        pages.Should().Be(7);
        if (sort == "budget")
        {
            seen.Select(i => i.GetProperty("budgetLevel").GetInt32()).Should().BeInAscendingOrder();
        }
        else
        {
            seen.Select(i => CatalogueSeeder.Fold(i.GetProperty("name").GetString()!)).Should().BeInAscendingOrder(StringComparer.Ordinal);
        }
    }

    [Fact]
    public async Task Relevance_paging_matches_the_single_page_order()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var all = Slugs(await client.GetJsonAsync("/api/v1/destinations?q=india&limit=60"));
        all.Should().HaveCount(20);

        var paged = new List<string>();
        string? cursor = null;
        do
        {
            var page = await client.GetJsonAsync("/api/v1/destinations?q=india&limit=3" + (cursor is null ? string.Empty : "&cursor=" + cursor));
            paged.AddRange(Slugs(page));
            cursor = page.GetProperty("nextCursor").GetString();
        }
        while (cursor is not null);

        paged.Should().Equal(all);
    }

    [Fact]
    public async Task A_cursor_from_another_search_or_a_tampered_one_is_refused()
    {
        var client = await TestUsers.AnonymousAsync(factory);
        var cursor = (await client.GetJsonAsync("/api/v1/destinations?limit=5")).GetProperty("nextCursor").GetString();

        var otherFilter = await client.GetAsync($"/api/v1/destinations?limit=5&budget=2&cursor={cursor}");
        otherFilter.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await otherFilter.ErrorCodeAsync()).Should().Be("validation.failed");

        (await client.GetAsync("/api/v1/destinations?cursor=not-a-cursor")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData("?budget=9")]
    [InlineData("?style=skydiving")]
    [InlineData("?month=13")]
    [InlineData("?continent=Atlantis")]
    [InlineData("?sort=random")]
    [InlineData("?limit=500")]
    public async Task Invalid_filters_are_explained(string query)
    {
        var response = await (await TestUsers.AnonymousAsync(factory)).GetAsync("/api/v1/destinations" + query);
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.ErrorCodeAsync()).Should().Be("validation.failed");
    }

    [Fact]
    public async Task A_place_shows_its_sources_and_the_closest_places_by_real_distance()
    {
        var detail = await (await TestUsers.AnonymousAsync(factory)).GetJsonAsync("/api/v1/destinations/kyoto");
        detail.GetProperty("place").GetProperty("countryName").GetString().Should().Be("Japan");
        detail.GetProperty("currency").GetString().Should().Be("JPY");
        detail.GetProperty("sources")[0].GetProperty("url").GetString().Should().StartWith("https://www.wikidata.org/wiki/Q");

        var nearby = detail.GetProperty("nearby").EnumerateArray().ToList();
        nearby.Should().HaveCount(4);
        nearby.Select(n => n.GetProperty("distanceKm").GetDouble()).Should().BeInAscendingOrder();
        nearby[0].GetProperty("place").GetProperty("slug").GetString().Should().Be("tokyo");
        // Kyoto to Tokyo is about 365 km as the crow flies.
        nearby[0].GetProperty("distanceKm").GetDouble().Should().BeInRange(355, 375);
    }

    [Fact]
    public async Task An_unknown_place_is_not_found()
    {
        var response = await (await TestUsers.AnonymousAsync(factory)).GetAsync("/api/v1/destinations/atlantis");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.ErrorCodeAsync()).Should().Be("destinations.not_found");
    }

    [Fact]
    public async Task Search_predicates_can_use_their_indexes()
    {
        // With 67 rows Postgres rightly prefers a sequential scan, so turn it off to prove that each
        // predicate is index-friendly (sargable) and will scale as the catalogue grows.
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DestinationsDbContext>();
        await db.Database.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await db.Database.ExecuteSqlRawAsync("SET enable_seqscan = off", TestContext.Current.CancellationToken);

        async Task<string> Plan(string sql)
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "EXPLAIN " + sql;
            var lines = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(TestContext.Current.CancellationToken);
            while (await reader.ReadAsync(TestContext.Current.CancellationToken))
            {
                lines.Add(reader.GetString(0));
            }

            return string.Join('\n', lines);
        }

        (await Plan("SELECT id FROM destinations.destinations WHERE search_name % 'kyto'")).Should().Contain("ix_destinations_search_name");
        (await Plan("SELECT id FROM destinations.destinations WHERE search_vector @@ websearch_to_tsquery('simple', 'kyoto')")).Should().Contain("ix_destinations_search_vector");
        (await Plan("SELECT id FROM destinations.destinations WHERE styles @> ARRAY['food']")).Should().Contain("ix_destinations_styles");
        (await Plan("SELECT id FROM destinations.destinations WHERE best_months @> ARRAY[3]::smallint[]")).Should().Contain("ix_destinations_best_months");
        (await Plan("SELECT id FROM destinations.destinations ORDER BY location <-> 'SRID=4326;POINT(77.2 28.6)'::geography LIMIT 4")).Should().Contain("ix_destinations_location");
    }
}
