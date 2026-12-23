using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Notifications.Features;

public sealed record MarkReadRequest(DateTimeOffset UpTo);

internal static class NotificationsEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var group = api.MapGroup("/notifications").WithTags("Notifications").RequireAuthorization();
        group.MapGet("/", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListNotificationsQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Your 30 latest notifications and how many are unread.");
        group.MapPost("/read", async (MarkReadRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new MarkReadCommand(user.GetUserId(), body.UpTo), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Marks everything up to a moment as read: send the newest createdAt you showed.");
    }
}
