namespace Atlas.Modules.Destinations.Features;

/// <summary>A place as it appears in lists and grids.</summary>
public sealed record DestinationCard(
    string Slug,
    string Name,
    string Kind,
    string CountryCode,
    string CountryName,
    string Continent,
    string Summary,
    int BudgetLevel,
    IReadOnlyList<int> BestMonths,
    IReadOnlyList<string> Styles,
    double Latitude,
    double Longitude,
    bool IsSaved);

/// <summary>One page of results. Pass <see cref="NextCursor"/> back as <c>cursor</c> for the next page; null means the end.</summary>
public sealed record DestinationPage(IReadOnlyList<DestinationCard> Items, int Total, string? NextCursor);

/// <param name="ByMeaning">False when only words could be compared.</param>
public sealed record PlaceSuggestions(IReadOnlyList<DestinationCard> Items, bool ByMeaning);

public sealed record NearbyPlace(DestinationCard Place, double DistanceKm);

public sealed record SourceNote(string Covers, string Source, string? Url, string? Licence);

public sealed record CollectionRef(Guid Id, string Name);

public sealed record DestinationDetail(
    DestinationCard Place,
    string? Currency,
    IReadOnlyList<NearbyPlace> Nearby,
    IReadOnlyList<CollectionRef> InMyCollections,
    IReadOnlyList<SourceNote> Sources,
    VisitInfo? Visited);

/// <summary>Present when the signed-in person marked the place as visited; the year is optional.</summary>
public sealed record VisitInfo(int? Year);

public sealed record CountryOption(string Code, string Name, string Continent, int Places);

public sealed record DestinationFilters(
    IReadOnlyList<CountryOption> Countries,
    IReadOnlyList<string> Continents,
    IReadOnlyList<string> Styles,
    IReadOnlyList<string> Kinds,
    int Total);

public sealed record SavedPlaceResponse(DestinationCard Place, DateTimeOffset SavedAt);

public sealed record CollectionSummary(Guid Id, string Name, string? Description, int PlaceCount, IReadOnlyList<string> PreviewNames, DateTimeOffset UpdatedAt);

public sealed record CollectionDetail(Guid Id, string Name, string? Description, IReadOnlyList<DestinationCard> Places, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record CollectionRequest(string? Name, string? Description);

/// <summary>A place in the compact shape the map draws.</summary>
public sealed record MapPlace(string Slug, string Name, string Kind, string CountryCode, int BudgetLevel, double Latitude, double Longitude);

public sealed record MapPlaces(IReadOnlyList<MapPlace> Places, int Total);

/// <summary>A sight from Wikidata, with its distance from the place or point asked about.</summary>
public sealed record AttractionResponse(Guid Id, string Name, string Kind, string? Description, double Latitude, double Longitude, double DistanceKm, string WikidataUrl);

public sealed record AttractionList(IReadOnlyList<AttractionResponse> Sights, double RadiusKm, SourceNote Source);

public sealed record NearPoint(IReadOnlyList<NearbyPlace> Places, IReadOnlyList<AttractionResponse> Sights, double RadiusKm);

public sealed record VisitedPlaceResponse(DestinationCard Place, int? Year, DateTimeOffset MarkedAt);

public sealed record VisitedRequest(int? Year);

/// <summary>One stop on a collection's route. <see cref="LegKm"/> is the straight-line distance from the previous stop (null for the first).</summary>
public sealed record RouteStop(string Slug, string Name, double Latitude, double Longitude, double? LegKm);

public sealed record CollectionRoute(Guid Id, string Name, IReadOnlyList<RouteStop> Stops, double TotalKm);
