namespace Atlas.Modules.Destinations.Domain;

/// <summary>A place someone wants to see one day (their bucket list). Private to its owner.</summary>
public sealed class SavedPlace
{
    public Guid UserId { get; init; }

    public Guid DestinationId { get; init; }

    public Destination Destination { get; init; } = null!;

    public DateTimeOffset SavedAt { get; init; }
}

/// <summary>A named list of places, such as "Monsoon weekends". Private to its owner until sharing arrives (M10).</summary>
public sealed class PlaceList
{
    public const int NameMax = 60;
    public const int DescriptionMax = 280;
    public const int MaxPerUser = 50;
    public const int MaxItems = 200;

    public Guid Id { get; init; }

    public Guid OwnerId { get; init; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    public List<CollectionItem> Items { get; init; } = [];
}

public sealed class CollectionItem
{
    public Guid CollectionId { get; init; }

    public Guid DestinationId { get; init; }

    public Destination Destination { get; init; } = null!;

    public int Position { get; set; }

    public DateTimeOffset AddedAt { get; init; }
}

public static class SavedRules
{
    public const int MaxSavedPlaces = 500;
}
