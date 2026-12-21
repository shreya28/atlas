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

public sealed record NearbyPlace(DestinationCard Place, double DistanceKm);

public sealed record SourceNote(string Covers, string Source, string? Url, string? Licence);

public sealed record CollectionRef(Guid Id, string Name);

public sealed record DestinationDetail(
    DestinationCard Place,
    string? Currency,
    IReadOnlyList<NearbyPlace> Nearby,
    IReadOnlyList<CollectionRef> InMyCollections,
    IReadOnlyList<SourceNote> Sources);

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
