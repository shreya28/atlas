using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Community.Domain;

public enum PostKind
{
    Post,
    Guide,
    Itinerary,
}

public enum Audience
{
    /// <summary>Only the author: a draft.</summary>
    Private,

    /// <summary>People who follow the author. Anybody may follow, so this is a smaller circle and not a secret.</summary>
    Followers,

    /// <summary>Everyone, signed in or not.</summary>
    Public,
}

/// <summary>
/// Something an author wrote for others. It holds its own copy of everything it shows, so it never leads back to a trip,
/// a journal or a photo that is private. Shown only while the author's profile is public.
/// </summary>
public sealed class Post(Guid id) : Entity<Guid>(id)
{
    public const int MaxTitle = 120;
    public const int MaxBody = 20_000;
    public const int MaxShortBody = 2000;
    public const int MaxPhotos = 10;
    public const int MaxPerDay = 50;

    public required Guid AuthorId { get; init; }

    public required PostKind Kind { get; init; }

    public string? Title { get; set; }

    public required string Body { get; set; }

    public Audience Audience { get; set; }

    public string? PlaceSlug { get; set; }

    public string? PlaceName { get; set; }

    public Itinerary? Itinerary { get; set; }

    public int LikeCount { get; init; }

    public int CommentCount { get; init; }

    /// <summary>Goes up with each edit. Not the row version, which changes whenever somebody likes the post.</summary>
    public int Revision { get; set; } = 1;

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When others could first see it; feeds are in this order. For a draft, when it was written.</summary>
    public DateTimeOffset PublishedAt { get; set; }

    public DateTimeOffset? EditedAt { get; set; }

    /// <summary>Set by a moderator. The author still sees the post, marked as removed; nobody else does.</summary>
    public DateTimeOffset? RemovedAt { get; set; }

    public List<PostPhoto> Photos { get; init; } = [];
}

/// <summary>A plan as its author reviewed it. Days have numbers and no dates.</summary>
public sealed class Itinerary
{
    public const int MaxDays = 90;
    public const int MaxItemsPerDay = 40;

    public List<ItineraryDay> Days { get; init; } = [];
}

public sealed class ItineraryDay
{
    public string? Title { get; init; }

    public List<ItineraryItem> Items { get; init; } = [];
}

public sealed class ItineraryItem
{
    public required string Title { get; init; }

    public required string Kind { get; init; }

    public string? Place { get; init; }
}

/// <summary>A copy made for the post. Deleting the original in Memories leaves it; deleting the post deletes it.</summary>
public sealed class PostPhoto(Guid id) : Entity<Guid>(id)
{
    public const int MaxDescription = 300;

    public required Guid PostId { get; init; }

    public int Position { get; set; }

    public int Width { get; init; }

    public int Height { get; init; }

    /// <summary>Read out to people who can't see the photo.</summary>
    public string? Description { get; set; }
}

public sealed class Comment(Guid id) : Entity<Guid>(id)
{
    public const int MaxBody = 1000;
    public const int MaxPerPost = 5000;

    public required Guid PostId { get; init; }

    public required Guid AuthorId { get; init; }

    /// <summary>The comment this answers. One level: an answer to an answer belongs to the same first comment.</summary>
    public Guid? ParentId { get; init; }

    public required string Body { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? RemovedAt { get; set; }
}

public sealed class Like
{
    public required Guid PostId { get; init; }

    public required Guid UserId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>A post kept for later. Nobody else can see it, the author included.</summary>
public sealed class SavedPost
{
    public required Guid UserId { get; init; }

    public required Guid PostId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class Follow
{
    public required Guid FollowerId { get; init; }

    public required Guid FolloweeId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Neither of the two sees the other in the community any more. The blocked person is not told.</summary>
public sealed class Block
{
    public required Guid BlockerId { get; init; }

    public required Guid BlockedId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>A list of places, guides and itineraries to share. The lists in the bucket list stay private.</summary>
public sealed class SharedList(Guid id) : Entity<Guid>(id), IAuditable
{
    public const int MaxTitle = 80;
    public const int MaxDescription = 500;
    public const int MaxPerPerson = 100;
    public const int MaxItems = 200;

    public required Guid OwnerId { get; init; }

    public required string Title { get; set; }

    public string? Description { get; set; }

    public Audience Audience { get; set; }

    public DateTimeOffset? RemovedAt { get; set; }

    public uint Version { get; init; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Exactly one of a place and a post.</summary>
public sealed class SharedListItem(Guid id) : Entity<Guid>(id)
{
    public required Guid CollectionId { get; init; }

    public string? PlaceSlug { get; init; }

    public string? PlaceName { get; init; }

    public string? PlaceCountry { get; init; }

    public Guid? PostId { get; init; }

    public DateTimeOffset AddedAt { get; init; }
}

public enum SubjectType
{
    Post,
    Comment,
    Collection,
    Profile,
}

public enum ReportReason
{
    Spam,
    Harassment,
    Hate,
    Sexual,
    Violence,
    Privacy,
    FalseInformation,
    Other,
}

public enum ReportStatus
{
    Open,
    Upheld,
    Dismissed,
}

/// <summary>One person's report. Who reported is never shown to the author, nor to the moderator.</summary>
public sealed class Report(Guid id) : Entity<Guid>(id)
{
    public const int MaxDetails = 500;

    public required Guid ReporterId { get; init; }

    public required SubjectType SubjectType { get; init; }

    public required Guid SubjectId { get; init; }

    public required Guid SubjectOwnerId { get; init; }

    public required ReportReason Reason { get; init; }

    public string? Details { get; init; }

    public ReportStatus Status { get; set; }

    public Guid? ResolvedBy { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Someone a moderator stopped from taking part. What they shared is hidden until it is lifted.</summary>
public sealed class Suspension
{
    public required Guid UserId { get; init; }

    public required Guid ModeratorId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
