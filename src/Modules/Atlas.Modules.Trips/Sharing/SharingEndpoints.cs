using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Trips.Sharing;

internal static class SharingEndpoints
{
    public static void Map(RouteGroupBuilder trips)
    {
        // Invitations you received. "invitationId", not "id": these are not writes to a trip you are on yet.
        trips.MapGet("/invitations", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new MyInvitationsQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Open invitations sent to your confirmed email address.");
        trips.MapPost("/invitations/{invitationId:guid}/accept", async (Guid invitationId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new AnswerInvitationCommand(user.GetUserId(), invitationId, true), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Joins the trip and answers with its id.");
        trips.MapPost("/invitations/{invitationId:guid}/decline", async (Guid invitationId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AnswerInvitationCommand(user.GetUserId(), invitationId, false), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // People
        trips.MapGet("/{id:guid}/members", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListPeopleQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Who is on the trip. The owner also gets the invitations.");
        trips.MapPut("/{id:guid}/members/{memberId:guid}", async (Guid id, Guid memberId, RoleRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ChangeRoleCommand(user.GetUserId(), id, memberId, body.Role), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Makes a member an Editor or a Viewer. Owner only.");
        trips.MapDelete("/{id:guid}/members/{memberId:guid}", async (Guid id, Guid memberId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new RemoveMemberCommand(user.GetUserId(), id, memberId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("The owner removes someone, or you leave. Files that person added are deleted.");
        trips.MapPost("/{id:guid}/invitations", async (Guid id, InviteRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new InviteCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(i => TypedResults.Created($"/api/v1/trips/{id}/members", i)))
            .WithSummary("Emails an invitation. The answer is the same whether or not the address has an account. Owner only.");
        trips.MapDelete("/{id:guid}/invitations/{invitationId:guid}", async (Guid id, Guid invitationId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RevokeInvitationCommand(user.GetUserId(), id, invitationId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Ideas
        trips.MapGet("/{id:guid}/ideas", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListIdeasQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        trips.MapPost("/{id:guid}/ideas", async (Guid id, IdeaRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new SuggestIdeaCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult(i => TypedResults.Created($"/api/v1/trips/{id}/ideas", i)));
        trips.MapPut("/{id:guid}/ideas/{ideaId:guid}/vote", async (Guid id, Guid ideaId, VoteRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new VoteCommand(user.GetUserId(), id, ideaId, body.Value), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("1 for, -1 against, 0 takes your vote back.");
        trips.MapPost("/{id:guid}/ideas/{ideaId:guid}/plan", async (Guid id, Guid ideaId, PlanIdeaRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new PlanIdeaCommand(user.GetUserId(), id, ideaId, body.Date), ct).ConfigureAwait(false)).ToHttpResult(a => TypedResults.Created($"/api/v1/trips/{id}", a)))
            .WithSummary("Puts an idea at the end of a day. Owner and editors.");
        trips.MapDelete("/{id:guid}/ideas/{ideaId:guid}", async (Guid id, Guid ideaId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveIdeaCommand(user.GetUserId(), id, ideaId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        // Chat
        trips.MapGet("/{id:guid}/messages", async (Guid id, Guid? before, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ListMessagesQuery(user.GetUserId(), id, before), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("The latest 50 messages, or the 50 before the given one.");
        trips.MapPost("/{id:guid}/messages", async (Guid id, MessageRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new PostMessageCommand(user.GetUserId(), id, body.Text), ct).ConfigureAwait(false)).ToHttpResult(m => TypedResults.Created($"/api/v1/trips/{id}/messages", m)));
        trips.MapDelete("/{id:guid}/messages/{messageId:guid}", async (Guid id, Guid messageId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveMessageCommand(user.GetUserId(), id, messageId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
    }
}
