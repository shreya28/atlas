using System.Text.Json;
using Atlas.AI.Contracts;
using Atlas.Modules.Planner.Domain;
using Atlas.Modules.Planner.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Atlas.Modules.Planner.Features;

/// <summary>Loads and saves plans with their revisions. Every load is limited to the owner's own plans.</summary>
internal sealed class PlanStore(PlannerDbContext db, ITripDrafts trips, IClock clock)
{
    private const int MaxMessages = 200;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly JsonSerializerOptions StepJson = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    public PlannerDbContext Db => db;

    public static string Write(IReadOnlyList<WorkflowStep> steps) => JsonSerializer.Serialize(steps, StepJson);

    /// <summary>The person's own plan, if it is still at the revision they were looking at.</summary>
    public async Task<Result<Plan>> LoadAsync(Guid userId, Guid planId, int revision, CancellationToken cancellationToken)
    {
        var plan = await db.Plans.SingleOrDefaultAsync(p => p.Id == planId && p.UserId == userId, cancellationToken).ConfigureAwait(false);
        if (plan is null) return PlannerErrors.NotFound;
        return plan.CurrentRevision == revision ? plan : PlannerErrors.Changed;
    }

    public async Task<Itinerary> ReadAsync(Guid planId, int number, CancellationToken cancellationToken)
    {
        var payload = await db.Revisions.AsNoTracking().Where(r => r.PlanId == planId && r.Number == number)
            .Select(r => r.Payload).SingleAsync(cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<Itinerary>(payload, Json) ?? throw new InvalidOperationException($"Plan {planId} revision {number} is empty.");
    }

    /// <summary>Adds the next revision; <see cref="SaveAsync"/> writes it.</summary>
    public void Revise(Plan plan, Itinerary itinerary, string source, int? restoredFrom = null)
    {
        plan.CurrentRevision++;
        db.Revisions.Add(new PlanRevision
        {
            PlanId = plan.Id,
            Number = plan.CurrentRevision,
            Source = source,
            RestoredFrom = restoredFrom,
            Payload = JsonSerializer.Serialize(itinerary, Json),
            CreatedAt = clock.UtcNow,
        });
    }

    /// <summary>Adds a chat message. Messages saved together get distinct times, so a reply always follows its question.</summary>
    public void Say(Plan plan, bool fromPerson, string text)
    {
        var at = clock.UtcNow.AddMilliseconds(db.Messages.Local.Count);
        db.Messages.Add(new PlanMessage(Ids.New()) { PlanId = plan.Id, FromPerson = fromPerson, Text = text, CreatedAt = at });
    }

    public async Task<Result<PlanResponse>> SaveAsync(Plan plan, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException
            || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation })
        {
            // Edited or deleted while the AI was answering: the row version moved on, the revision number is taken, or the plan is gone.
            return PlannerErrors.Changed;
        }

        return await DescribeAsync(plan, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The revision an undo would bring back, or null at the beginning. An undo counts as the state it restored.</summary>
    public async Task<int?> PreviousAsync(Plan plan, CancellationToken cancellationToken)
    {
        var restored = await db.Revisions.AsNoTracking().Where(r => r.PlanId == plan.Id && r.RestoredFrom != null)
            .ToDictionaryAsync(r => r.Number, r => r.RestoredFrom!.Value, cancellationToken).ConfigureAwait(false);
        return Previous(plan.CurrentRevision, restored);
    }

    internal static int? Previous(int current, IReadOnlyDictionary<int, int> restored)
    {
        while (restored.TryGetValue(current, out var from)) current = from;
        return current > 1 ? current - 1 : null;
    }

    public async Task<PlanResponse> DescribeAsync(Plan plan, CancellationToken cancellationToken)
    {
        var now = await ReadAsync(plan.Id, plan.CurrentRevision, cancellationToken).ConfigureAwait(false);
        var before = plan.CurrentRevision > 1 ? await ReadAsync(plan.Id, plan.CurrentRevision - 1, cancellationToken).ConfigureAwait(false) : null;
        var sources = await db.Revisions.AsNoTracking().Where(r => r.PlanId == plan.Id).OrderBy(r => r.Number)
            .Select(r => r.Source).ToListAsync(cancellationToken).ConfigureAwait(false);
        var messages = await db.Messages.AsNoTracking().Where(m => m.PlanId == plan.Id)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(MaxMessages)
            .Select(m => new PlanMessageResponse(m.Id, m.FromPerson, m.Text, m.CreatedAt)).ToListAsync(cancellationToken).ConfigureAwait(false);
        messages.Reverse();
        var trip = plan.SavedTripId is { } id && await trips.ExistsAsync(plan.UserId, id, cancellationToken).ConfigureAwait(false) ? id : (Guid?)null;

        return new PlanResponse(
            plan.Id,
            plan.DestinationSlug,
            plan.DestinationName,
            plan.CountryName,
            plan.StartDate,
            plan.Travellers,
            plan.Budget,
            plan.Currency,
            plan.Pace,
            plan.Interests,
            plan.Notes,
            plan.CurrentRevision,
            sources[0],
            sources.Contains(RevisionSources.Ai),
            await PreviousAsync(plan, cancellationToken).ConfigureAwait(false) is not null,
            now.Summary,
            now.EstimatedTotal,
            [.. now.Days.Select((d, i) => new PlanDayResponse(i + 1, plan.StartDate.AddDays(i), d.Title, d.Items))],
            before is null ? [] : ItineraryRules.Compare(before, now),
            messages,
            trip,
            trip is not null && plan.SavedRevision == plan.CurrentRevision,
            plan.Steps is null ? [] : [.. (JsonSerializer.Deserialize<IReadOnlyList<WorkflowStep>>(plan.Steps, StepJson) ?? []).Select(s => new PlanStepResponse(s.Name, JsonNamingPolicy.CamelCase.ConvertName(s.Outcome.ToString()), s.Detail))]);
    }
}
