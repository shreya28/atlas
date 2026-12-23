using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace Atlas.Modules.Community.Features;

internal static class CommunityEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var community = api.MapGroup("/community").WithTags("Community");
        var members = community.MapGroup("").RequireAuthorization();
        // Writing that others notice is limited by person, so that nobody can flood a feed or somebody's notices.
        var writes = members.MapGroup("").RequireRateLimiting(CommunityRules.RateLimitPolicy);

        // ---- Reading: open to everyone, signed in or not ----
        community.MapGet("/feed", async (string? cursor, string? place, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new FeedQuery(FeedScope.Everyone, user.GetUserIdOrNull(), cursor, place), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Public posts, newest first, 20 at a time.");
        community.MapGet("/guides", async (string? cursor, string? place, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new FeedQuery(FeedScope.Guides, user.GetUserIdOrNull(), cursor, place), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Public guides and itineraries, newest first; for one place with ?place=.");
        community.MapGet("/posts/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetPostQuery(id, user.GetUserIdOrNull()), ct).ConfigureAwait(false)).ToHttpResult());
        community.MapGet("/posts/{id:guid}/comments", async (Guid id, string? cursor, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListCommentsQuery(id, user.GetUserIdOrNull(), cursor), ct).ConfigureAwait(false)).ToHttpResult());
        community.MapGet("/photos/{id:guid}", (Guid id, HttpResponse response, ClaimsPrincipal user, IAuthorizationService authorization, ISender sender, CancellationToken ct) =>
            PhotoAsync(id, false, response, user, authorization, sender, ct));
        community.MapGet("/photos/{id:guid}/thumbnail", (Guid id, HttpResponse response, ClaimsPrincipal user, IAuthorizationService authorization, ISender sender, CancellationToken ct) =>
            PhotoAsync(id, true, response, user, authorization, sender, ct));
        community.MapGet("/profiles/{handle}", async (string handle, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetProfileQuery(handle, user.GetUserIdOrNull()), ct).ConfigureAwait(false)).ToHttpResult());
        community.MapGet("/people/{id:guid}/posts", async (Guid id, string? cursor, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new FeedQuery(FeedScope.Person, user.GetUserIdOrNull(), cursor, null, id), ct).ConfigureAwait(false)).ToHttpResult());
        community.MapGet("/people/{id:guid}/collections", async (Guid id, string? cursor, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListCollectionsQuery(user.GetUserIdOrNull(), id, cursor), ct).ConfigureAwait(false)).ToHttpResult());
        community.MapGet("/collections", async (string? cursor, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListCollectionsQuery(user.GetUserIdOrNull(), null, cursor), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Everyone's public collections, newest first.");
        community.MapGet("/collections/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetCollectionQuery(id, user.GetUserIdOrNull()), ct).ConfigureAwait(false)).ToHttpResult());

        // ---- Your own ----
        members.MapGet("/feed/following", async (string? cursor, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new FeedQuery(FeedScope.Following, user.GetUserId(), cursor), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Posts by the people you follow and by you, newest first.");
        members.MapGet("/feed/saved", async (string? cursor, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new FeedQuery(FeedScope.Saved, user.GetUserId(), cursor), ct).ConfigureAwait(false)).ToHttpResult());
        members.MapGet("/people", async (string? text, string? style, string? after, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new FindPeopleQuery(user.GetUserId(), text, style, after), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("People who chose to be listed. Needs an account, so that the list can't be collected anonymously.");
        members.MapGet("/following", (ClaimsPrincipal user, ISender sender, CancellationToken ct) => MineAsync(Relation.Following, user, sender, ct));
        members.MapGet("/followers", (ClaimsPrincipal user, ISender sender, CancellationToken ct) => MineAsync(Relation.Followers, user, sender, ct));
        members.MapGet("/blocks", (ClaimsPrincipal user, ISender sender, CancellationToken ct) => MineAsync(Relation.Blocked, user, sender, ct));
        members.MapGet("/trips/{id:guid}/outline", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new TripOutlineQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("A trip you own as a starting point for an itinerary: no dates, times, costs, notes, bookings or people. Shares nothing.");

        // ---- Posts ----
        writes.MapPost("/posts", async (SavePostRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SavePostCommand(user.GetUserId(), null, body), ct).ConfigureAwait(false)).ToHttpResult(p => TypedResults.Created($"/api/v1/community/posts/{p.Id}", p)))
            .WithSummary("Needs a public profile. Photos are copied from your memories; an itinerary is stored as you send it and has no link to a trip.");
        writes.MapPut("/posts/{id:guid}", async (Guid id, SavePostRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SavePostCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        members.MapDelete("/posts/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeletePostCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        Switch(members, "/posts/{id:guid}/like", (user, id, on) => new LikePostCommand(user, id, on));
        Switch(members, "/posts/{id:guid}/save", (user, id, on) => new KeepPostCommand(user, id, on));
        writes.MapPost("/posts/{id:guid}/trip", async (Guid id, CopyItineraryRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new CopyItineraryCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(t => TypedResults.Created($"/api/v1/trips/{t.Id}", t)))
            .WithSummary("Makes a private trip of your own from a shared itinerary.");

        writes.MapPost("/posts/{id:guid}/comments", async (Guid id, AddCommentRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddCommentCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(c => TypedResults.Created($"/api/v1/community/posts/{id}/comments", c)));
        members.MapDelete("/comments/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DeleteCommentCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Your own comment, or one on your own post. Its answers go with it.");

        // ---- People ----
        Switch(writes, "/people/{id:guid}/follow", (user, id, on) => new FollowCommand(user, id, on));
        Switch(members, "/people/{id:guid}/block", (user, id, on) => new BlockCommand(user, id, on));
        members.MapDelete("/followers/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveFollowerCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // ---- Collections ----
        writes.MapPost("/collections", async (SaveCollectionRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveCollectionCommand(user.GetUserId(), null, body), ct).ConfigureAwait(false)).ToHttpResult(c => TypedResults.Created($"/api/v1/community/collections/{c.Id}", c)));
        writes.MapPut("/collections/{id:guid}", async (Guid id, SaveCollectionRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveCollectionCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        members.MapDelete("/collections/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeleteCollectionCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        members.MapPost("/collections/{id:guid}/items", async (Guid id, AddCollectionItemRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddCollectionItemCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        members.MapDelete("/collections/{id:guid}/items/{itemId:guid}", async (Guid id, Guid itemId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveCollectionItemCommand(user.GetUserId(), id, itemId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // ---- Reporting and moderation ----
        writes.MapPost("/reports", async (ReportRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ReportCommand(user.GetUserId(), body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Reports a post, comment, collection or profile (by the person's id). The author is not told who reported it.");
        var moderation = api.MapGroup("/moderation").WithTags("Moderation").RequireAuthorization(CommunityRules.ModeratorsPolicy);
        moderation.MapGet("/reports", async (bool? decided, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListReportsQuery(decided ?? false), ct).ConfigureAwait(false)).ToHttpResult());
        moderation.MapPost("/decisions", async (DecisionRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DecideCommand(user.GetUserId(), body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }

    /// <summary>PUT turns something on, DELETE turns it off; repeating either changes nothing.</summary>
    private static void Switch(RouteGroupBuilder group, string path, Func<Guid, Guid, bool, IRequest<Unit>> command)
    {
        group.MapPut(path, async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(command(user.GetUserId(), id, true), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        group.MapDelete(path, async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(command(user.GetUserId(), id, false), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }

    private static async Task<IResult> MineAsync(Relation relation, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
        (await sender.Send(new MyPeopleQuery(user.GetUserId(), relation), ct).ConfigureAwait(false)).ToHttpResult();

    private static async Task<IResult> PhotoAsync(Guid id, bool thumbnail, HttpResponse response, ClaimsPrincipal user, IAuthorizationService authorization, ISender sender, CancellationToken ct)
    {
        var moderator = (await authorization.AuthorizeAsync(user, CommunityRules.ModeratorsPolicy).ConfigureAwait(false)).Succeeded;
        return (await sender.Send(new GetPhotoQuery(id, thumbnail, user.GetUserIdOrNull(), moderator), ct).ConfigureAwait(false)).ToHttpResult(content =>
        {
            // The browser asks every time, so that a post taken back or removed is gone at once.
            response.Headers.CacheControl = "private, no-cache";
            response.Headers.XContentTypeOptions = "nosniff";
            response.Headers.ContentSecurityPolicy = "sandbox";
            return TypedResults.Stream(content, "image/webp", entityTag: new EntityTagHeaderValue($"\"{id:N}{(thumbnail ? "t" : "f")}\""));
        });
    }
}
