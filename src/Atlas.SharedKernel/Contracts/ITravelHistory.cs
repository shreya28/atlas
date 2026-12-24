namespace Atlas.SharedKernel.Contracts;

/// <summary>A trip that is over. Its places are the ones on its route; nothing planned, spent or written comes along.</summary>
public sealed record PastTrip(Guid Id, string Title, DateOnly StartDate, DateOnly EndDate, int People, IReadOnlyList<PastStop> Stops);

/// <summary>A place on the route, in order. The slug is null for a place typed by hand.</summary>
public sealed record PastStop(string? Slug, string Name, string? Country, double? Latitude, double? Longitude, DateOnly? ArriveOn);

/// <summary>The trips a person has been on (implemented by Trips): over in the trip's own time zone, and not cancelled.</summary>
public interface ITripHistory
{
    Task<IReadOnlyList<PastTrip>> CompletedAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>Where a catalogue place is.</summary>
public sealed record PlaceOrigin(string Slug, string Name, CountryRef Country);

public sealed record CountryRef(string Code, string Name, string Continent);

/// <summary>A place someone marked as visited, with the year if they gave one.</summary>
public sealed record VisitedMark(PlaceOrigin Place, int? Year);

/// <summary>What the destinations catalogue adds to a person's travels (implemented by Destinations).</summary>
public interface IPlaceHistory
{
    Task<IReadOnlyList<VisitedMark>> MarkedAsync(Guid userId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<string, PlaceOrigin>> OriginsAsync(IReadOnlyCollection<string> slugs, CancellationToken cancellationToken);

    Task<IReadOnlyList<CountryRef>> CountriesAsync(CancellationToken cancellationToken);
}

/// <summary>How much a person kept from a year. Numbers only.</summary>
public sealed record MemoryCount(int Year, int Entries, int Media);

/// <summary>Counts a person's own journal entries, photos and videos by the year they are from (implemented by Memories).</summary>
public interface IMemoryCounts
{
    Task<IReadOnlyList<MemoryCount>> ByYearAsync(Guid userId, CancellationToken cancellationToken);
}
