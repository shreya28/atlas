using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Destinations.Features;

internal static class DestinationsEndpoints
{
    public static void MapCatalogue(RouteGroupBuilder api)
    {
        var destinations = api.MapGroup("/destinations").WithTags("Destinations");

        destinations.MapGet("/", async (
                [FromQuery(Name = "q")] string? text,
                [FromQuery(Name = "budget")] int? budgetMax,
                string? continent,
                string? country,
                [FromQuery(Name = "style")] string[]? styles,
                int? month,
                string? sort,
                string? cursor,
                int? limit,
                ClaimsPrincipal user,
                ISender sender,
                CancellationToken ct) =>
                (await sender.Send(new SearchDestinationsQuery(text, budgetMax, continent, country?.ToUpperInvariant(), styles ?? [], month, sort, cursor, limit, user.GetUserIdOrNull()), ct).ConfigureAwait(false))
                .ToHttpResult())
            .WithSummary("Searches and filters the catalogue. Typo-tolerant text search; budget is the highest tier wanted (1–4); every chosen style must match; month is when to go. Pages with an opaque cursor.");

        destinations.MapGet("/filters", async (ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetDestinationFiltersQuery(), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("The countries, continents, trip styles and kinds that the catalogue contains, for building filters.");

        destinations.MapGet("/{slug}", async (string slug, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetDestinationQuery(slug, user.GetUserIdOrNull()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("One place with its sources, the closest places in the catalogue and, when signed in, whether you saved it.");
    }

    public static void MapSaved(RouteGroupBuilder api)
    {
        var saved = api.MapGroup("/me/saved-places").WithTags("Bucket list").RequireAuthorization();

        saved.MapGet("/", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListSavedPlacesQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult());

        saved.MapPut("/{slug}", async (string slug, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SavePlaceCommand(user.GetUserId(), slug), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Adds a place to your bucket list. Saving twice is fine.");

        saved.MapDelete("/{slug}", async (string slug, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UnsavePlaceCommand(user.GetUserId(), slug), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        var collections = api.MapGroup("/me/collections").WithTags("Bucket list").RequireAuthorization();

        collections.MapGet("/", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListCollectionsQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult());

        collections.MapPost("/", async (CollectionRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new CreateCollectionCommand(user.GetUserId(), body.Name, body.Description), ct).ConfigureAwait(false))
            .ToHttpResult(c => TypedResults.Created($"/api/v1/me/collections/{c.Id}", c)));

        collections.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetCollectionQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());

        collections.MapPut("/{id:guid}", async (Guid id, CollectionRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UpdateCollectionCommand(user.GetUserId(), id, body.Name, body.Description), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        collections.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeleteCollectionCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        collections.MapPut("/{id:guid}/places/{slug}", async (Guid id, string slug, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddToCollectionCommand(user.GetUserId(), id, slug), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        collections.MapDelete("/{id:guid}/places/{slug}", async (Guid id, string slug, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveFromCollectionCommand(user.GetUserId(), id, slug), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }
}
