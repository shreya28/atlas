using System.Text.Json;
using Atlas.Modules.Planner.Domain;
using Atlas.Modules.Planner.Features;
using Atlas.Modules.Planner.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Planner.Assistant;

internal sealed record AskRequest(string? Text);

/// <param name="Before">What it changes or removes; null for something new.</param>
/// <param name="After">What there will be; null if it goes.</param>
/// <param name="Status"><c>pending</c>, <c>applied</c>, <c>dismissed</c> or <c>failed</c>.</param>
internal sealed record ProposalResponse(Guid Id, TripItemPlan? Before, TripItemPlan? After, string Status);

internal sealed record AssistantMessageResponse(Guid Id, bool FromPerson, string Text, DateTimeOffset CreatedAt, IReadOnlyList<string> Sources, IReadOnlyList<ProposalResponse> Proposals);

/// <param name="CanAsk">False on a trip with other people: their plans don't go to an AI company because one of them asks.</param>
internal sealed record AssistantResponse(bool CanAsk, IReadOnlyList<AssistantMessageResponse> Messages);

internal static class AssistantErrors
{
    public static readonly Error NoTrip = Error.NotFound("trips.not_found", "We couldn’t find that trip.");

    public static readonly Error SharedTrip = Error.Conflict("assistant.shared_trip", "The assistant works only on trips you’re on alone, because the others haven’t agreed to share their plans with an AI company.");

    public static readonly Error Unavailable = Error.Unavailable("assistant.unavailable", "No AI service could answer just now, and nothing has changed. Try again in a few minutes.");

    public static readonly Error NoProposal = Error.NotFound("assistant.proposal_not_found", "That suggestion is no longer there.");

    public static readonly Error Decided = Error.Conflict("assistant.decided", "You’ve already answered that suggestion.");
}

/// <summary>Reads conversations. Every query is limited to the person's own.</summary>
internal static class Conversations
{
    private const int MaxMessages = 100;

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static IQueryable<AssistantMessage> MessagesOf(this PlannerDbContext db, Guid userId, Guid tripId) => db.AssistantMessages.Where(m => m.UserId == userId && m.TripId == tripId);

    public static async Task<AssistantResponse> DescribeAsync(this PlannerDbContext db, Guid userId, Guid tripId, TripSnapshot trip, CancellationToken ct)
    {
        var messages = await db.MessagesOf(userId, tripId).AsNoTracking().Include(m => m.Proposals)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(MaxMessages).ToListAsync(ct).ConfigureAwait(false);
        messages.Reverse();
        return new(trip.People == 1, [.. messages.Select(m => new AssistantMessageResponse(
            m.Id,
            m.FromPerson,
            m.Text,
            m.CreatedAt,
            JsonSerializer.Deserialize<IReadOnlyList<string>>(m.Sources, Json) ?? [],
            [.. m.Proposals.OrderBy(p => p.Position).Select(p => new ProposalResponse(p.Id, Read(p.Before), Read(p.After), p.Status))]))]);
    }

    public static TripItemPlan? Read(string? plan) => plan is null ? null : JsonSerializer.Deserialize<TripItemPlan>(plan, Json);

    public static string? Write(TripItemPlan? plan) => plan is null ? null : JsonSerializer.Serialize(plan, Json);
}

internal sealed record AssistantQuery(Guid UserId, Guid TripId) : IRequest<AssistantResponse>;

internal sealed class AssistantQueryHandler(PlannerDbContext db, ITripWorkspace trips) : IRequestHandler<AssistantQuery, AssistantResponse>
{
    public async Task<Result<AssistantResponse>> Handle(AssistantQuery request, CancellationToken cancellationToken) =>
        await trips.ReadAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false) is { } trip
            ? await db.DescribeAsync(request.UserId, request.TripId, trip, cancellationToken).ConfigureAwait(false)
            : AssistantErrors.NoTrip;
}

internal sealed record AskCommand(Guid UserId, Guid TripId, AskRequest Body) : IRequest<AssistantResponse>;

internal sealed class AskValidator : AbstractValidator<AskCommand>
{
    public AskValidator() => RuleFor(x => x.Body.Text).NotEmpty().WithMessage("Ask something about your trip.").MaximumLength(AssistantMessage.MaxText).OverridePropertyName("text");
}

internal sealed class AskHandler(PlannerDbContext db, TripAssistant assistant, ITripWorkspace trips, IClock clock) : IRequestHandler<AskCommand, AssistantResponse>
{
    private const int History = 6;

    public async Task<Result<AssistantResponse>> Handle(AskCommand request, CancellationToken cancellationToken)
    {
        var (userId, tripId) = (request.UserId, request.TripId);
        if (await trips.ReadAsync(userId, tripId, cancellationToken).ConfigureAwait(false) is not { } trip) return AssistantErrors.NoTrip;
        if (trip.People != 1) return AssistantErrors.SharedTrip;

        var text = request.Body.Text!.Trim();
        var history = await db.MessagesOf(userId, tripId).AsNoTracking().OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(History).ToListAsync(cancellationToken).ConfigureAwait(false);
        history.Reverse();
        var answer = await assistant.AskAsync(userId, trip, history, text, cancellationToken).ConfigureAwait(false);
        if (!answer.IsSuccess) return answer.Error;

        // The trip may have been deleted while the AI was thinking; its conversation went with it.
        if (await trips.ReadAsync(userId, tripId, cancellationToken).ConfigureAwait(false) is not { } now) return AssistantErrors.NoTrip;
        var at = clock.UtcNow;
        db.AssistantMessages.Add(new(Ids.New()) { UserId = userId, TripId = tripId, FromPerson = true, Text = text, CreatedAt = at });
        var reply = new AssistantMessage(Ids.New())
        {
            UserId = userId,
            TripId = tripId,
            Text = answer.Value.Reply,
            Sources = JsonSerializer.Serialize(answer.Value.Sources, Conversations.Json),
            CreatedAt = at.AddMilliseconds(1), // so that it always follows its question
        };
        reply.Proposals.AddRange(answer.Value.Changes.Select((c, i) => new AssistantProposal(Ids.New())
        {
            MessageId = reply.Id,
            UserId = userId,
            TripId = tripId,
            Position = i,
            ItemId = c.Item?.Id,
            ItemVersion = c.Item?.Version,
            Before = Conversations.Write(c.Before),
            After = Conversations.Write(c.After),
        }));
        db.AssistantMessages.Add(reply);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return await db.DescribeAsync(userId, tripId, now, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>The only way from a suggestion to a change, and only a person's own request leads here.</summary>
internal sealed record DecideCommand(Guid UserId, Guid TripId, Guid ProposalId, bool Confirm) : IRequest<AssistantResponse>;

internal sealed class DecideHandler(PlannerDbContext db, ITripWorkspace trips, IClock clock) : IRequestHandler<DecideCommand, AssistantResponse>
{
    public async Task<Result<AssistantResponse>> Handle(DecideCommand request, CancellationToken cancellationToken)
    {
        var (userId, tripId) = (request.UserId, request.TripId);
        if (await trips.ReadAsync(userId, tripId, cancellationToken).ConfigureAwait(false) is null) return AssistantErrors.NoTrip;
        var mine = db.AssistantProposals.Where(p => p.Id == request.ProposalId && p.UserId == userId && p.TripId == tripId);
        if (await mine.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is not { } proposal) return AssistantErrors.NoProposal;

        // Taken first, in one statement: two clicks at once make one change.
        var now = clock.UtcNow;
        var status = request.Confirm ? ProposalStatus.Applied : ProposalStatus.Dismissed;
        var taken = await mine.Where(p => p.Status == ProposalStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, status).SetProperty(p => p.DecidedAt, now), cancellationToken).ConfigureAwait(false);
        if (taken == 0) return AssistantErrors.Decided;

        if (request.Confirm)
        {
            var done = false;
            try
            {
                var item = proposal.ItemId is { } id ? new TripItemRef(id, proposal.ItemVersion ?? 0) : null;
                // Not stopped halfway if the person leaves: what is recorded must be what happened.
                var changed = await trips.ChangeAsync(userId, tripId, item, Conversations.Read(proposal.After), CancellationToken.None).ConfigureAwait(false);
                done = changed.IsSuccess;
                if (!done) return changed.Error!;
            }
            finally
            {
                if (!done)
                {
                    await mine.ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, ProposalStatus.Failed), CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        return await trips.ReadAsync(userId, tripId, cancellationToken).ConfigureAwait(false) is { } trip
            ? await db.DescribeAsync(userId, tripId, trip, cancellationToken).ConfigureAwait(false)
            : AssistantErrors.NoTrip;
    }
}

internal sealed record ClearConversationCommand(Guid UserId, Guid TripId) : IRequest<Unit>;

internal sealed class ClearConversationHandler(PlannerDbContext db) : IRequestHandler<ClearConversationCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ClearConversationCommand request, CancellationToken cancellationToken)
    {
        await db.MessagesOf(request.UserId, request.TripId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed class PlannerTripData(PlannerDbContext db) : ITripDataOwner
{
    public Task DeleteForTripsAsync(IReadOnlyCollection<Guid> tripIds, CancellationToken cancellationToken) =>
        db.AssistantMessages.Where(m => tripIds.Contains(m.TripId)).ExecuteDeleteAsync(cancellationToken);
}
