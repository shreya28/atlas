using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.Modules.Memories.Domain;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Net.Http.Headers;

namespace Atlas.Modules.Memories.Features;

internal static class MemoriesEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var journals = api.MapGroup("/journals").WithTags("Memories").RequireAuthorization();
        journals.MapGet("", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListJournalsQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Your journals, and those shared with a trip you are on.");
        journals.MapPost("", async (SaveJournalRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveJournalCommand(user.GetUserId(), null, body), ct).ConfigureAwait(false)).ToHttpResult(j => TypedResults.Created($"/api/v1/journals/{j.Id}", j)));
        journals.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetJournalQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        journals.MapPut("/{id:guid}", async (Guid id, SaveJournalRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveJournalCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        journals.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DeleteJournalCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Deletes a journal and its entries. The photos stay in your memories.");
        journals.MapPost("/{id:guid}/entries", async (Guid id, SaveEntryRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveEntryCommand(user.GetUserId(), id, null, body), ct).ConfigureAwait(false)).ToHttpResult(e => TypedResults.Created($"/api/v1/journals/{id}", e)));
        journals.MapPut("/{id:guid}/entries/{entryId:guid}", async (Guid id, Guid entryId, SaveEntryRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveEntryCommand(user.GetUserId(), id, entryId, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        journals.MapDelete("/{id:guid}/entries/{entryId:guid}", async (Guid id, Guid entryId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeleteEntryCommand(user.GetUserId(), id, entryId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // A POST, so that what somebody looks for in their own journal is not written to logs or browser history with the address.
        api.MapPost("/memories/search", async (SearchMemoriesRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SearchMemoriesQuery(user.GetUserId(), body.Text ?? ""), ct).ConfigureAwait(false)).ToHttpResult())
            .WithTags("Memories").RequireAuthorization().RequireRateLimiting(SearchRateLimit.Policy)
            .WithSummary("Searches your own journal entries, captions and places, by meaning and by words. Uses a local model only.");

        var media = api.MapGroup("/media").WithTags("Memories").RequireAuthorization();
        media.MapGet("", async (string? cursor, Guid? tripId, bool? mediaOnly, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new TimelineQuery(user.GetUserId(), cursor, tripId, mediaOnly ?? false), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Your own photos, videos and journal entries, newest first, 60 at a time.");
        media.MapPost("", async (IFormFile file, HttpRequest http, [FromHeader(Name = "Idempotency-Key")] Guid? key, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            {
                DateOnly? date = DateOnly.TryParseExact(http.Form["date"].ToString(), "yyyy-MM-dd", out var d) ? d : null;
                Guid? trip = null;
                if (http.Form["tripId"].ToString() is { Length: > 0 } given)
                {
                    if (!Guid.TryParse(given, out var parsed))
                    {
                        return ResultHttpExtensions.ToProblem(MemoryErrors.Invalid("tripId", "Choose one of your trips."));
                    }

                    trip = parsed;
                }

                var content = file.OpenReadStream();
                await using (content.ConfigureAwait(false))
                {
                    return (await sender.Send(new UploadMediaCommand(user.GetUserId(), content, date, trip, http.Form["keepLocation"] == "true", key), ct).ConfigureAwait(false))
                        .ToHttpResult(m => TypedResults.Created($"/api/v1/media/{m.Id}/file", m));
                }
            })
            .DisableAntiforgery() // Checked by the API-wide header check instead (AntiforgeryValidation).
            .WithMetadata(new RequestSizeLimitAttribute(MediaItem.MaxVideoBytes + (64 * 1024)))
            .WithFormOptions(multipartBodyLengthLimit: MediaItem.MaxVideoBytes + (64 * 1024))
            .WithSummary("Adds a photo (JPEG, PNG, WebP, 25 MB) or video (MP4, MOV, 100 MB). Multipart: file, date, tripId, keepLocation. Hidden data is removed; the place is kept only with keepLocation=true.");
        media.MapGet("/{id:guid}/file", async (Guid id, bool? download, HttpResponse response, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                File(response, await sender.Send(new GetMediaFileQuery(user.GetUserId(), id, false), ct).ConfigureAwait(false), id, "f", download ?? false))
            .WithSummary("The photo or video, when it is yours or shared with you. Supports ranges.");
        media.MapGet("/{id:guid}/thumbnail", async (Guid id, HttpResponse response, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            File(response, await sender.Send(new GetMediaFileQuery(user.GetUserId(), id, true), ct).ConfigureAwait(false), id, "t", false));
        media.MapPut("/{id:guid}", async (Guid id, EditMediaRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new EditMediaCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult());
        media.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeleteMediaCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        var albums = api.MapGroup("/albums").WithTags("Memories").RequireAuthorization();
        albums.MapGet("", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListAlbumsQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult());
        albums.MapPost("", async (SaveAlbumRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveAlbumCommand(user.GetUserId(), null, body), ct).ConfigureAwait(false)).ToHttpResult(a => TypedResults.Created($"/api/v1/albums/{a.Id}", a)));
        albums.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetAlbumQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        albums.MapPut("/{id:guid}", async (Guid id, SaveAlbumRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveAlbumCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        albums.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DeleteAlbumCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Deletes an album. The photos in it stay.");
        albums.MapPost("/{id:guid}/items", async (Guid id, AddToAlbumRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddToAlbumCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        albums.MapDelete("/{id:guid}/items/{mediaId:guid}", async (Guid id, Guid mediaId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveFromAlbumCommand(user.GetUserId(), id, mediaId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }

    private static IResult File(HttpResponse response, SharedKernel.Results.Result<MediaFile> found, Guid id, string variant, bool download) => found.ToHttpResult(f =>
    {
        // The browser may keep a copy but must ask every time, so that ending the sharing takes effect at once.
        response.Headers.CacheControl = "private, no-cache";
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers.ContentSecurityPolicy = "sandbox";
        return TypedResults.File(f.Content, f.ContentType, download ? f.FileName : null, entityTag: new EntityTagHeaderValue($"\"{id:N}{variant}\""), enableRangeProcessing: true);
    });
}
