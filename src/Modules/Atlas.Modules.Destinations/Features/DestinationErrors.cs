using Atlas.SharedKernel.Results;

namespace Atlas.Modules.Destinations.Features;

internal static class DestinationErrors
{
    public static readonly Error NotFound = Error.NotFound("destinations.not_found", "We couldn’t find that place.");

    // Someone else's collection answers exactly like a missing one, so ids can't be probed.
    public static readonly Error CollectionNotFound = Error.NotFound("collections.not_found", "We couldn’t find that collection.");

    public static readonly Error TooManySaved = Error.Conflict("saved.limit", $"You can save up to {Domain.SavedRules.MaxSavedPlaces} places. Remove some to save more.");

    public static readonly Error TooManyCollections = Error.Conflict("collections.limit", $"You can have up to {Domain.PlaceList.MaxPerUser} collections.");

    public static readonly Error CollectionFull = Error.Conflict("collections.full", $"A collection holds up to {Domain.PlaceList.MaxItems} places.");

    public static readonly Error TooManyVisited = Error.Conflict("visited.limit", $"You can mark up to {Domain.VisitedPlace.MaxPerUser} places as visited.");

    public static Error BadCursor => Error.Validation(new Dictionary<string, string[]> { ["cursor"] = ["This page link has expired. Start the search again."] });
}
