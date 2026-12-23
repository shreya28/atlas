using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Memories.Domain;

/// <summary>Who can see a journal or an album. Sharing with everyone comes with reporting and moderation in M10.</summary>
public enum Visibility
{
    Private,

    /// <summary>The people who are on its trip at that moment, as long as its owner is too.</summary>
    Trip,
}

public sealed class Journal(Guid id) : Entity<Guid>(id), IAuditable
{
    public const int MaxTitle = 120;
    public const int MaxPerPerson = 200;

    public required Guid OwnerId { get; init; }

    public Guid? TripId { get; set; }

    public required string Title { get; set; }

    public Visibility Visibility { get; set; }

    public uint Version { get; init; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class JournalEntry(Guid id) : Entity<Guid>(id), IAuditable
{
    public const int MaxTitle = 160;
    public const int MaxBody = 20_000;
    public const int MaxPerJournal = 1000;
    public const int MaxMedia = 30;

    public required Guid JournalId { get; init; }

    public string? Title { get; set; }

    public required string Body { get; set; }

    public DateOnly HappenedOn { get; set; }

    public string? PlaceName { get; set; }

    public uint Version { get; init; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public enum MediaKind
{
    Photo,
    Video,
}

/// <summary>A photo or video. It is its owner's alone, unless it is in an entry or album that is shared.</summary>
public sealed class MediaItem(Guid id) : Entity<Guid>(id), IAuditable
{
    public const long MaxPhotoBytes = 25 * 1024 * 1024;
    public const long MaxVideoBytes = 100 * 1024 * 1024;
    public const long QuotaBytesPerPerson = 1024L * 1024 * 1024;
    public const int MaxPerPerson = 5000;
    public const int MaxCaption = 500;
    public const int MaxPlace = 120;

    public required Guid OwnerId { get; init; }

    /// <summary>Only for the owner's own sorting; it shares nothing.</summary>
    public Guid? TripId { get; set; }

    public Guid? EntryId { get; set; }

    public MediaKind Kind { get; init; }

    /// <summary>What is stored: the photo and its small copy, or the video.</summary>
    public long SizeBytes { get; init; }

    public int Width { get; init; }

    public int Height { get; init; }

    public int? DurationSeconds { get; init; }

    public DateOnly TakenOn { get; set; }

    public string? Caption { get; set; }

    public string? PlaceName { get; set; }

    /// <summary>Kept only when the owner asked for it at upload, and shown to nobody else.</summary>
    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    public Guid? RequestKey { get; init; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class Album(Guid id) : Entity<Guid>(id), IAuditable
{
    public const int MaxTitle = 120;
    public const int MaxPerPerson = 200;
    public const int MaxItems = 500;

    public required Guid OwnerId { get; init; }

    public Guid? TripId { get; set; }

    public required string Title { get; set; }

    public Visibility Visibility { get; set; }

    public uint Version { get; init; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class AlbumItem
{
    public required Guid AlbumId { get; init; }

    public required Guid MediaId { get; init; }

    public DateTimeOffset AddedAt { get; init; }
}
