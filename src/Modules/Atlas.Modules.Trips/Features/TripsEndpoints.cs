using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.Modules.Trips.Documents;
using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Sharing;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Trips.Features;

internal static class TripsEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var trips = api.MapGroup("/trips").WithTags("Trips").RequireAuthorization();
        trips.AddEndpointFilter<TripChangeFilter>();
        SharingEndpoints.Map(trips);

        trips.MapGet("/", async (string? when, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListTripsQuery(user.GetUserId(), when), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Your trips: upcoming (default, under way first), past, or all.");

        trips.MapPost("/", async (CreateTripRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new CreateTripCommand(user.GetUserId(), body), ct).ConfigureAwait(false))
            .ToHttpResult(c => TypedResults.Created($"/api/v1/trips/{c.Id}", c)));

        trips.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetTripQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());

        trips.MapPut("/{id:guid}", async (Guid id, UpdateTripRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new UpdateTripCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Edits the trip. Send the version you read; a newer one answers 409 trips.changed. Same length, new dates: the plan moves with it.");

        trips.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DeleteTripCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Deletes the trip with everything on it, including its files. Owner only.");

        // Places on the route
        trips.MapPost("/{id:guid}/stops", async (Guid id, StopRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddStopCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(s => TypedResults.Created($"/api/v1/trips/{id}", s)));
        trips.MapPut("/{id:guid}/stops/order", async (Guid id, ReorderRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ReorderStopsCommand(user.GetUserId(), id, body.Ids), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trips.MapPut("/{id:guid}/stops/{stopId:guid}", async (Guid id, Guid stopId, StopRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UpdateStopCommand(user.GetUserId(), id, stopId, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trips.MapDelete("/{id:guid}/stops/{stopId:guid}", async (Guid id, Guid stopId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveStopCommand(user.GetUserId(), id, stopId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Days and activities
        trips.MapPut("/{id:guid}/days/{date}", async (Guid id, DateOnly date, DayRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UpdateDayCommand(user.GetUserId(), id, date, body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trips.MapPut("/{id:guid}/days/{date}/order", async (Guid id, DateOnly date, ReorderRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ReorderDayCommand(user.GetUserId(), id, date, body.Ids), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Sets the order of a day's activities. Send every id on the day exactly once.");
        trips.MapPost("/{id:guid}/activities", async (Guid id, ActivityRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AddActivityCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(a => TypedResults.Created($"/api/v1/trips/{id}", a)));
        trips.MapPut("/{id:guid}/activities/{activityId:guid}", async (Guid id, Guid activityId, ActivityRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new UpdateActivityCommand(user.GetUserId(), id, activityId, body), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Edits an activity; a new date moves it to the end of that day. Send the version you read.");
        trips.MapDelete("/{id:guid}/activities/{activityId:guid}", async (Guid id, Guid activityId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveActivityCommand(user.GetUserId(), id, activityId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Stays and journeys
        trips.MapPost("/{id:guid}/stays", async (Guid id, StayRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveStayCommand(user.GetUserId(), id, null, body), ct).ConfigureAwait(false)).ToHttpResult(s => TypedResults.Created($"/api/v1/trips/{id}", s)));
        trips.MapPut("/{id:guid}/stays/{stayId:guid}", async (Guid id, Guid stayId, StayRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveStayCommand(user.GetUserId(), id, stayId, body), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapDelete("/{id:guid}/stays/{stayId:guid}", async (Guid id, Guid stayId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveStayCommand(user.GetUserId(), id, stayId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trips.MapPost("/{id:guid}/transport", async (Guid id, TransportRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveTransportCommand(user.GetUserId(), id, null, body), ct).ConfigureAwait(false)).ToHttpResult(l => TypedResults.Created($"/api/v1/trips/{id}", l)));
        trips.MapPut("/{id:guid}/transport/{legId:guid}", async (Guid id, Guid legId, TransportRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SaveTransportCommand(user.GetUserId(), id, legId, body), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapDelete("/{id:guid}/transport/{legId:guid}", async (Guid id, Guid legId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveTransportCommand(user.GetUserId(), id, legId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Documents
        trips.MapGet("/{id:guid}/documents", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListDocumentsQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapPost("/{id:guid}/documents", async (Guid id, IFormFile file, HttpRequest http, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            {
                if (file.Length > TripDocument.MaxBytes)
                {
                    return ResultHttpExtensions.ToProblem(TripErrors.Invalid("file", "Choose a file of up to 10 MB."));
                }

                using var buffer = new MemoryStream((int)file.Length);
                await file.CopyToAsync(buffer, ct).ConfigureAwait(false);
                var kind = http.Form["kind"].ToString();
                return (await sender.Send(new UploadDocumentCommand(user.GetUserId(), id, file.FileName, string.IsNullOrEmpty(kind) ? null : kind, buffer.ToArray(), http.Form["share"] == "true"), ct).ConfigureAwait(false))
                    .ToHttpResult(d => TypedResults.Created($"/api/v1/trips/{id}/documents/{d.Id}/file", d));
            })
            .DisableAntiforgery() // Checked by the API-wide header check instead (AntiforgeryValidation).
            .WithFormOptions(multipartBodyLengthLimit: TripDocument.MaxBytes + 64 * 1024)
            .WithSummary("Uploads a PDF, JPEG, PNG or WebP of up to 10 MB (multipart: file, kind, share). Only you can open it unless share is true. The type is read from the file itself.");
        trips.MapGet("/{id:guid}/documents/{documentId:guid}/file", async (Guid id, Guid documentId, HttpResponse response, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GetDocumentFileQuery(user.GetUserId(), id, documentId), ct).ConfigureAwait(false)).ToHttpResult(f =>
                {
                    // Private, always a download (never rendered in the app's origin), never cached by shared caches.
                    response.Headers.CacheControl = "private, no-store";
                    response.Headers.XContentTypeOptions = "nosniff";
                    response.Headers.ContentSecurityPolicy = "sandbox";
                    return TypedResults.File(f.Content, f.ContentType, f.FileName);
                }))
            .WithSummary("Downloads the file: your own, or one shared with the trip.");
        trips.MapPut("/{id:guid}/documents/{documentId:guid}/sharing", async (Guid id, Guid documentId, ShareDocumentRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ShareDocumentCommand(user.GetUserId(), id, documentId, body.IsShared), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Shares your document with everyone on the trip, or takes it back.");
        trips.MapDelete("/{id:guid}/documents/{documentId:guid}", async (Guid id, Guid documentId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveDocumentCommand(user.GetUserId(), id, documentId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Packing
        trips.MapGet("/{id:guid}/packing", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListPackingQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapPost("/{id:guid}/packing", async (Guid id, PackingRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SavePackingCommand(user.GetUserId(), id, null, body), ct).ConfigureAwait(false)).ToHttpResult(p => TypedResults.Created($"/api/v1/trips/{id}/packing", p)));
        trips.MapPost("/{id:guid}/packing/unpack-all", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UnpackAllCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        trips.MapPut("/{id:guid}/packing/{itemId:guid}", async (Guid id, Guid itemId, PackingRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SavePackingCommand(user.GetUserId(), id, itemId, body), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapDelete("/{id:guid}/packing/{itemId:guid}", async (Guid id, Guid itemId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemovePackingCommand(user.GetUserId(), id, itemId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Reminders (each person's own)
        trips.MapGet("/{id:guid}/reminders", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListRemindersQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapPost("/{id:guid}/reminders", async (Guid id, ReminderRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new AddReminderCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(r => TypedResults.Created($"/api/v1/trips/{id}/reminders", r)))
            .WithSummary("Emails you at the given time (to your confirmed address only).");
        trips.MapDelete("/{id:guid}/reminders/{reminderId:guid}", async (Guid id, Guid reminderId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveReminderCommand(user.GetUserId(), id, reminderId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }
}
