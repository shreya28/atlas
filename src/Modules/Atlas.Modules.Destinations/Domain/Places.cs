using NetTopologySuite.Geometries;

namespace Atlas.Modules.Destinations.Domain;

/// <summary>
/// A notable sight near a catalogue place: name, kind, description and coordinates from Wikidata (CC0).
/// Seeded with the catalogue; <see cref="Rank"/> keeps Wikidata's notability order (most-linked first).
/// </summary>
public sealed class Attraction
{
    public Guid Id { get; init; }

    /// <summary>The catalogue place it was found for. Distance queries ignore this and use the location.</summary>
    public Guid DestinationId { get; set; }

    public Destination Destination { get; init; } = null!;

    public required string Name { get; set; }

    public required string Kind { get; set; }

    public string? Description { get; set; }

    public required Point Location { get; set; }

    public required string WikidataId { get; init; }

    public int Rank { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public static class AttractionKinds
{
    public static readonly IReadOnlyList<string> All = ["museum", "worship", "historic", "nature", "landmark"];
}

/// <summary>A place someone has been to, with the year if they want to record it. Private to its owner.</summary>
public sealed class VisitedPlace
{
    public const int MaxPerUser = 2000;
    public const int EarliestYear = 1900;

    public Guid UserId { get; init; }

    public Guid DestinationId { get; init; }

    public Destination Destination { get; init; } = null!;

    public short? Year { get; set; }

    public DateTimeOffset MarkedAt { get; set; }
}
