namespace Atlas.Modules.Memories.Features;

public sealed record SavedResponse(Guid Id);

/// <summary><paramref name="Version"/> is needed when editing.</summary>
public sealed record SaveJournalRequest(string Title, Guid? TripId, string Visibility, uint? Version);

public sealed record SaveEntryRequest(string? Title, string Body, DateOnly Date, string? Place, IReadOnlyList<Guid>? MediaIds, uint? Version);

public sealed record SaveAlbumRequest(string Title, Guid? TripId, string Visibility, uint? Version);

public sealed record AddToAlbumRequest(IReadOnlyList<Guid> MediaIds);

/// <summary><paramref name="KeepLocation"/>: false forgets where it was taken; true changes nothing.</summary>
public sealed record EditMediaRequest(string? Caption, string? Place, DateOnly Date, Guid? TripId, bool KeepLocation);

/// <summary>For anyone but the owner, <c>TripId</c>, <c>Latitude</c>, <c>Longitude</c> and <c>SizeBytes</c> are null.</summary>
public sealed record MediaResponse(
    Guid Id, string Kind, int Width, int Height, int? DurationSeconds, DateOnly Date, string? Caption, string? Place,
    bool IsMine, Guid? EntryId, Guid? TripId, double? Latitude, double? Longitude, long? SizeBytes);

public sealed record TripTag(Guid Id, string Title);

public sealed record JournalSummary(Guid Id, string Title, TripTag? Trip, string Visibility, bool IsMine, string Author, int Entries, DateOnly? From, DateOnly? To, Guid? CoverId);

public sealed record EntryResponse(Guid Id, string? Title, string Body, DateOnly Date, string? Place, IReadOnlyList<MediaResponse> Media, uint Version);

public sealed record JournalResponse(Guid Id, string Title, TripTag? Trip, string Visibility, bool IsMine, string Author, uint Version, IReadOnlyList<EntryResponse> Entries);

public sealed record AlbumSummary(Guid Id, string Title, TripTag? Trip, string Visibility, bool IsMine, string Author, int Items, Guid? CoverId);

public sealed record AlbumResponse(Guid Id, string Title, TripTag? Trip, string Visibility, bool IsMine, string Author, uint Version, IReadOnlyList<MediaResponse> Items);

public sealed record SearchMemoriesRequest(string? Text);

/// <summary>Best first. <paramref name="ByMeaning"/> is false when only words could be compared.</summary>
public sealed record MemorySearchResponse(IReadOnlyList<TimelineItem> Items, bool ByMeaning);

public sealed record StorageUse(long UsedBytes, long LimitBytes);

public sealed record EntryNote(Guid Id, Guid JournalId, string JournalTitle, string? Title, string Excerpt, string? Place);

/// <summary>One photo, video or journal entry; exactly one of the two is set.</summary>
public sealed record TimelineItem(DateOnly Date, MediaResponse? Media, EntryNote? Entry);

public sealed record TimelineResponse(IReadOnlyList<TimelineItem> Items, string? NextCursor, StorageUse Storage);
