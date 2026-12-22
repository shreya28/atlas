using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Features;
using Atlas.Modules.Destinations.Seed;

namespace Atlas.UnitTests;

public sealed class CatalogueRulesTests
{
    [Theory]
    [InlineData("Reykjavík", "reykjavik")]
    [InlineData("Hội An", "hoi an")]
    [InlineData("  Mexico City ", "mexico city")]
    [InlineData("Đà Nẵng", "da nang")]
    [InlineData("Zürich", "zurich")]
    public void Fold_removes_case_and_accents(string input, string expected) => CatalogueSeeder.Fold(input).Should().Be(expected);

    [Fact]
    public void Stable_ids_depend_only_on_the_slug()
    {
        CatalogueSeeder.StableId("kyoto").Should().Be(CatalogueSeeder.StableId("kyoto")).And.NotBe(CatalogueSeeder.StableId("tokyo"));
        CatalogueSeeder.StableId("kyoto").ToString()[19].Should().BeOneOf('8', '9', 'a', 'b'); // RFC 9562 variant
    }

    [Theory]
    [InlineData("100%", @"100\%")]
    [InlineData("a_b", @"a\_b")]
    [InlineData(@"c:\x", @"c:\\x")]
    public void Like_patterns_escape_wildcards(string input, string expected) => CatalogueSql.EscapeLike(input).Should().Be(expected);

    [Fact]
    public void Cursors_round_trip_and_reject_garbage()
    {
        var cursor = new CatalogueCursor(CatalogueSort.Relevance, "ABC123", "kyoto", "kyoto", 3, 1.234567m);
        CatalogueCursor.TryDecode(cursor.Encode()).Should().Be(cursor);
        CatalogueCursor.TryDecode("%%%").Should().BeNull();
        CatalogueCursor.TryDecode("e30").Should().NotBeNull(); // "{}" decodes, then fails the sort/filter check in the handler
    }

    [Fact]
    public void Filter_fingerprint_changes_with_every_filter()
    {
        var a = new CatalogueFilter("Goa", "goa", 2, "Asia", "IN", ["beaches"], 12);
        a.Fingerprint().Should().Be((a with { Text = "GOA" }).Fingerprint(), "only the folded text counts");
        new[] { a with { Folded = "go" }, a with { BudgetMax = 3 }, a with { Continent = "Europe" }, a with { Country = "PT" }, a with { Styles = ["food"] }, a with { Month = 1 } }
            .Select(f => f.Fingerprint()).Should().NotContain(a.Fingerprint());
    }

    [Fact]
    public void The_seed_files_are_complete_and_consistent()
    {
        var (editorial, facts) = CatalogueSeeder.Load();
        editorial.Destinations.Should().HaveCount(67);
        editorial.Destinations.Select(d => d.Slug).Should().OnlyHaveUniqueItems().And.BeEquivalentTo(facts.Destinations.Select(f => f.Slug));
        facts.Licence.Should().Be("CC0 1.0");
        foreach (var d in editorial.Destinations)
        {
            d.Slug.Should().MatchRegex("^[a-z0-9]+(-[a-z0-9]+)*$");
            d.Budget.Should().BeInRange(1, 4);
            d.Months.Should().NotBeEmpty().And.OnlyContain(m => m >= 1 && m <= 12).And.OnlyHaveUniqueItems();
            d.Styles.Should().NotBeEmpty().And.OnlyContain(s => CatalogueRules.Styles.Contains(s));
            CatalogueRules.Kinds.Should().Contain(d.Kind);
            d.Summary.Length.Should().BeInRange(20, 400);
            CatalogueRules.Continents.Should().Contain(editorial.Continents[d.Country]);
            facts.Countries.Should().Contain(c => c.Code == d.Country);
        }

        foreach (var f in facts.Destinations)
        {
            f.Qid.Should().MatchRegex("^Q[0-9]+$");
            f.Latitude.Should().BeInRange(-90, 90);
            f.Longitude.Should().BeInRange(-180, 180);
        }

        facts.Countries.Should().OnlyContain(c => c.Currency == null || c.Currency.Length == 3);
    }

    [Fact]
    public void The_sights_file_is_consistent_with_the_catalogue()
    {
        var (editorial, _) = CatalogueSeeder.Load();
        var sights = CatalogueSeeder.LoadAttractions();
        sights.Licence.Should().Be("CC0 1.0");
        sights.Attractions.Should().NotBeEmpty();
        sights.Attractions.Select(a => a.Qid).Should().OnlyHaveUniqueItems();
        var slugs = editorial.Destinations.Select(d => d.Slug).ToHashSet();
        foreach (var a in sights.Attractions)
        {
            slugs.Should().Contain(a.Destination);
            a.Qid.Should().MatchRegex("^Q[0-9]+$");
            a.Name.Should().NotBeNullOrWhiteSpace().And.NotMatchRegex("^Q[0-9]+$");
            AttractionKinds.All.Should().Contain(a.Kind);
            a.Latitude.Should().BeInRange(-90, 90);
            a.Longitude.Should().BeInRange(-180, 180);
        }

        sights.Attractions.GroupBy(a => a.Destination).Should().OnlyContain(g => g.Count() <= 8);
    }

    [Fact]
    public void Attraction_ids_are_stable_and_distinct_from_place_ids()
    {
        CatalogueSeeder.StableId("attraction:Q123").Should().Be(CatalogueSeeder.StableId("attraction:Q123"))
            .And.NotBe(CatalogueSeeder.StableId("q123"));
    }
}
