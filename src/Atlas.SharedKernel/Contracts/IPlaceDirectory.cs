namespace Atlas.SharedKernel.Contracts;

/// <summary>A catalogue place as another module may see it: enough to name and locate it, never its tables.</summary>
public sealed record PlaceRef(string Slug, string Name, string CountryName, double Latitude, double Longitude, string? Currency);

/// <summary>Read-only access to the destinations catalogue for other modules (implemented by Destinations).</summary>
public interface IPlaceDirectory
{
    Task<PlaceRef?> FindAsync(string slug, CancellationToken cancellationToken);
}
