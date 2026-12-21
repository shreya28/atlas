using NetTopologySuite.Geometries;

namespace Atlas.Modules.Destinations.Domain;

/// <summary>A country in the catalogue. Facts come from Wikidata (CC0); see <see cref="WikidataId"/>.</summary>
public sealed class Country
{
    public required string Code { get; init; }

    public required string Name { get; set; }

    public required string Continent { get; set; }

    public string? Currency { get; set; }

    public required string WikidataId { get; set; }
}

/// <summary>
/// A curated place. Coordinates come from Wikidata (CC0); the summary, trip styles,
/// best months and budget tier are Atlas editorial judgements and are labelled as such in the product.
/// </summary>
public sealed class Destination
{
    public Guid Id { get; init; }

    public required string Slug { get; init; }

    public required string Name { get; set; }

    public required string Kind { get; set; }

    public required string CountryCode { get; set; }

    public Country Country { get; init; } = null!;

    /// <summary>WGS 84 point, stored as PostGIS <c>geography</c>.</summary>
    public required Point Location { get; set; }

    public required string Summary { get; set; }

    /// <summary>Months (1–12) that the editors recommend.</summary>
    public short[] BestMonths { get; set; } = [];

    /// <summary>1 shoestring, 2 moderate, 3 comfortable, 4 premium. A relative tier, not a price.</summary>
    public short BudgetLevel { get; set; }

    public string[] Styles { get; set; } = [];

    public required string WikidataId { get; set; }

    /// <summary>Name folded to lower-case ASCII, for typo-tolerant trigram matching.</summary>
    public required string SearchName { get; set; }

    /// <summary>Folded country, continent and kind, so "japan" or "island" find places.</summary>
    public required string SearchKeywords { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public static class CatalogueRules
{
    public static readonly IReadOnlyList<string> Styles =
        ["adventure", "beaches", "cities", "culture", "food", "mountains", "nature", "nightlife", "road-trips", "wellness"];

    public static readonly IReadOnlyList<string> Kinds = ["city", "town", "region", "island", "park"];

    public static readonly IReadOnlyList<string> Continents = ["Africa", "Asia", "Europe", "North America", "Oceania", "South America"];
}
