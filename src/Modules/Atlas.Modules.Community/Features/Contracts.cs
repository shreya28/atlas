namespace Atlas.Modules.Community.Features;

public sealed record SavedResponse(Guid Id);

/// <summary>A photo in a post: one it already has (<paramref name="Id"/>), or one of your own memories to copy (<paramref name="MediaId"/>).</summary>
public sealed record PhotoChoice(Guid? Id, Guid? MediaId, string? Description);

/// <summary><paramref name="Kind"/> is fixed once posted. <paramref name="Revision"/> is needed when editing.</summary>
public sealed record SavePostRequest(string Kind, string? Title, string? Body, string Audience, string? PlaceSlug, ItineraryBody? Itinerary, IReadOnlyList<PhotoChoice>? Photos, int? Revision);

public sealed record ItineraryBody(IReadOnlyList<ItineraryDayBody> Days);

public sealed record ItineraryDayBody(string? Title, IReadOnlyList<ItineraryItemBody> Items);

public sealed record ItineraryItemBody(string Title, string Kind, string? Place);

/// <summary>A trip of your own as a starting point for a post. Nothing is shared by asking for it.</summary>
public sealed record TripOutlineResponse(string Title, PlaceTag? Place, ItineraryBody Itinerary);

public sealed record CopyItineraryRequest(string Title, DateOnly StartDate, string Currency);

public sealed record AddCommentRequest(string Body, Guid? ParentId);

public sealed record PlaceTag(string Slug, string Name);

/// <summary><c>Handle</c> is null only for yourself, before you have one.</summary>
public sealed record AuthorTag(Guid Id, string Name, string? Handle, string? AvatarUrl);

public sealed record PhotoResponse(Guid Id, int Width, int Height, string? Description);

/// <summary>In a list, a long text is cut (<c>IsExcerpt</c>) and an itinerary comes as its number of days only.</summary>
public sealed record PostResponse(
    Guid Id, string Kind, string? Title, string Body, bool IsExcerpt, AuthorTag Author, PlaceTag? Place, string Audience, DateTimeOffset PublishedAt, DateTimeOffset? EditedAt,
    IReadOnlyList<PhotoResponse> Photos, int Days, ItineraryBody? Itinerary, int Likes, int Comments, bool Liked, bool Saved, bool IsMine, bool Removed, int Revision);

public sealed record PostPage(IReadOnlyList<PostResponse> Items, string? NextCursor);

public sealed record CommentResponse(Guid Id, AuthorTag Author, string Body, DateTimeOffset CreatedAt, bool IsMine, bool CanDelete, IReadOnlyList<CommentResponse> Replies);

public sealed record CommentPage(IReadOnlyList<CommentResponse> Items, string? NextCursor);

public sealed record PersonResponse(Guid Id, string Name, string? Handle, string? Bio, string? HomeCity, string? AvatarUrl, IReadOnlyList<string> TravelStyles, bool IsMe, bool Following);

public sealed record PersonPage(IReadOnlyList<PersonResponse> Items, string? NextCursor);

/// <summary><c>Blocked</c> means that you blocked them; the other way round there is no profile to see.</summary>
public sealed record ProfileResponse(PersonResponse Person, bool IsPublic, bool FollowsYou, bool Blocked, int Posts, int Followers, int Following);

public sealed record SaveCollectionRequest(string Title, string? Description, string Audience, IReadOnlyList<string>? Places, uint? Version);

public sealed record AddCollectionItemRequest(string? PlaceSlug, Guid? PostId);

public sealed record CollectionSummary(Guid Id, string Title, string? Description, string Audience, AuthorTag Owner, int Items, bool IsMine, bool Removed);

public sealed record CollectionPage(IReadOnlyList<CollectionSummary> Items, string? NextCursor);

public sealed record CollectionPlace(string Slug, string Name, string? Country);

public sealed record CollectionItemResponse(Guid Id, CollectionPlace? Place, PostResponse? Post);

/// <summary><c>Unavailable</c>: posts in it that you can't see, or that are gone from view.</summary>
public sealed record CollectionResponse(CollectionSummary Collection, IReadOnlyList<CollectionItemResponse> Items, int Unavailable, uint Version);

public sealed record ReportRequest(string Subject, Guid Id, string Reason, string? Details);

/// <summary>Everything reported about one thing. Who reported it is left out.</summary>
public sealed record ReportedItem(
    string Subject, Guid Id, Guid OwnerId, string OwnerName, string? OwnerHandle, bool OwnerSuspended, bool Removed, bool Exists, Guid? PostId,
    string? Title, string? Text, IReadOnlyList<PhotoResponse> Photos, IReadOnlyList<string> Reasons, IReadOnlyList<string> Details, int Reports, DateTimeOffset FirstReportedAt, DateTimeOffset? DecidedAt);

public sealed record DecisionRequest(string Subject, Guid Id, string Decision);
