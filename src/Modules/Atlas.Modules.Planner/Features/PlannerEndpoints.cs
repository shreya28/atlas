using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.Modules.Planner.Assistant;
using Atlas.Modules.Planner.Evaluation;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Planner.Features;

internal static class PlannerEndpoints
{
    public const string AiRateLimitPolicy = "planner-ai";

    public static void Map(RouteGroupBuilder api)
    {
        var planner = api.MapGroup("/planner").WithTags("Planner").RequireAuthorization();

        planner.MapGet("/status", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new PlannerStatusQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Whether you accepted the current AI notice, and how many AI requests you have left.");
        planner.MapPut("/consent", async (ConsentRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new GiveConsentCommand(user.GetUserId(), body), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Accepts the AI notice for the planner. Send the version that was shown.");
        planner.MapDelete("/consent", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new WithdrawConsentCommand(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Withdraws it. Nothing more is sent to AI providers; your plans stay.");

        var evaluations = api.MapGroup("/admin/ai/evaluations").WithTags("Admin").RequireAuthorization(AdminRules.Policy);
        evaluations.MapGet("/status", async (ISender sender, CancellationToken ct) =>
                (await sender.Send(new EvaluationStatusQuery(), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Whether an evaluation is running on this server, and when it runs by itself. For admins.");
        evaluations.MapPost("/", async (ISender sender, CancellationToken ct) =>
                (await sender.Send(new StartEvaluationCommand(), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.Accepted((string?)null)))
            .WithSummary("Starts one with invented trips. It uses up to six AI requests of the free allowance. For admins.");

        var plans = planner.MapGroup("/plans");
        plans.MapGet("/", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new ListPlansQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult());
        plans.MapPost("/", async (CreatePlanRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new CreatePlanCommand(user.GetUserId(), body), ct).ConfigureAwait(false)).ToHttpResult(p => TypedResults.Created($"/api/v1/planner/plans/{p.Id}", p)))
            .RequireRateLimiting(AiRateLimitPolicy)
            .WithSummary("Makes a plan, with AI or from the catalogue alone. If no AI can answer, you get a catalogue plan and startedAs says so.");
        plans.MapGet("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetPlanQuery(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult());
        plans.MapDelete("/{id:guid}", async (Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new DeletePlanCommand(user.GetUserId(), id), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));
        plans.MapPost("/{id:guid}/chat", async (Guid id, ChatRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ChatCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult())
            .RequireRateLimiting(AiRateLimitPolicy)
            .WithSummary("Asks the AI about the plan or for a change. Send the revision you read; changes lists what is different.");
        plans.MapPost("/{id:guid}/edits", async (Guid id, EditRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new EditPlanCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Makes one change by hand: add, replace, remove, move or title. No AI is involved.");
        plans.MapPost("/{id:guid}/undo", async (Guid id, UndoRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UndoCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult());
        plans.MapPost("/{id:guid}/trip", async (Guid id, SaveTripRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SaveTripCommand(user.GetUserId(), id, body), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Saves the plan to My Trips. An unchanged plan returns the trip it already made.");

        var assistant = planner.MapGroup("/trips/{tripId:guid}/assistant");
        assistant.MapGet("/", async (Guid tripId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new AssistantQuery(user.GetUserId(), tripId), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Your own conversation with the assistant about a trip, with the changes it suggested.");
        assistant.MapPost("/", async (Guid tripId, AskRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new AskCommand(user.GetUserId(), tripId, body), ct).ConfigureAwait(false)).ToHttpResult())
            .RequireRateLimiting(AiRateLimitPolicy)
            .WithSummary("Asks about a trip that you are on alone. The answer may suggest changes; none is made until you confirm it.");
        assistant.MapDelete("/", async (Guid tripId, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ClearConversationCommand(user.GetUserId(), tripId), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .WithSummary("Deletes the conversation. Changes you confirmed stay.");
        assistant.MapPost("/suggestions/{id:guid}/confirm", async (Guid tripId, Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DecideCommand(user.GetUserId(), tripId, id, true), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Makes one suggested change, exactly as it was shown. No AI is involved.");
        assistant.MapPost("/suggestions/{id:guid}/dismiss", async (Guid tripId, Guid id, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DecideCommand(user.GetUserId(), tripId, id, false), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("Turns one down.");
    }
}
