namespace Atlas.SharedKernel.Contracts;

/// <summary>A catalogue place as another module may see it: enough to name and locate it, never its tables.</summary>
public sealed record PlaceRef(string Slug, string Name, string CountryName, double Latitude, double Longitude, string? Currency);

/// <summary>A sight in the catalogue.</summary>
public sealed record SightRef(string Name, string Kind, string? Description, double Latitude, double Longitude);

/// <summary>What the catalogue knows about a place, for planning a visit. Sights come most notable first.</summary>
public sealed record PlaceGuide(PlaceRef Place, string Summary, IReadOnlyList<int> BestMonths, IReadOnlyList<SightRef> Sights);

/// <summary>Read-only access to the destinations catalogue for other modules (implemented by Destinations).</summary>
public interface IPlaceDirectory
{
    Task<PlaceRef?> FindAsync(string slug, CancellationToken cancellationToken);

    Task<PlaceGuide?> GuideAsync(string slug, CancellationToken cancellationToken);
}
