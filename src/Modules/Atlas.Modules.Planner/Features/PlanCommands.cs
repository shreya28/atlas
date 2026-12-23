using Atlas.Modules.Planner.Domain;
using Atlas.Modules.Planner.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Planner.Features;

// ---- Create ----

internal sealed record CreatePlanCommand(Guid UserId, CreatePlanRequest Body) : IRequest<PlanResponse>;

internal sealed class CreatePlanValidator : AbstractValidator<CreatePlanCommand>
{
    public static readonly IReadOnlyList<string> Interests = ["adventure", "beaches", "cities", "culture", "food", "mountains", "nature", "nightlife", "road-trips", "wellness"];

    public CreatePlanValidator(IClock clock)
    {
        RuleFor(x => x.Body.Place).NotEmpty().WithMessage("Choose where you’re going.").MaximumLength(100).OverridePropertyName("place");
        RuleFor(x => x.Body.StartDate)
            .Must(d => d >= Today(clock).AddDays(-1) && d <= Today(clock).AddYears(3)) // a day's grace: it may still be yesterday where they are
            .WithMessage("Choose a first day from today up to three years ahead.").OverridePropertyName("startDate");
        RuleFor(x => x.Body.Days).InclusiveBetween(1, Itinerary.MaxDays).WithMessage($"A plan can be 1 to {Itinerary.MaxDays} days long.").OverridePropertyName("days");
        RuleFor(x => x.Body.Travellers).InclusiveBetween(1, Plan.MaxTravellers).WithMessage($"Plan for 1 to {Plan.MaxTravellers} people.").OverridePropertyName("travellers");
        RuleFor(x => x.Body.Budget).InclusiveBetween(1, 1_000_000_000).When(x => x.Body.Budget is not null).WithMessage("Enter a budget above zero, or leave it empty.").OverridePropertyName("budget");
        RuleFor(x => x.Body.Currency).NotNull().Matches("^[A-Z]{3}$").WithMessage("Use a three-letter currency code, such as INR.").OverridePropertyName("currency");
        RuleFor(x => x.Body.Pace).Must(p => p is "relaxed" or "balanced" or "full").WithMessage("Choose a pace.").OverridePropertyName("pace");
        RuleFor(x => x.Body.Interests).Must(i => i is null || i.All(Interests.Contains)).WithMessage("Choose interests from the list.").OverridePropertyName("interests");
        RuleFor(x => x.Body.Notes).MaximumLength(Plan.MaxNotes).OverridePropertyName("notes");
    }

    private static DateOnly Today(IClock clock) => DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
}

internal sealed class CreatePlanHandler(PlannerDbContext db, PlanStore store, PlanWorkflow workflow, IPlaceDirectory places) : IRequestHandler<CreatePlanCommand, PlanResponse>
{
    public const string FellBack =
        "No AI service could make a plan just now, so I built this one from sights in the Atlas catalogue. It doesn’t use your notes or budget. Ask me for changes in a few minutes, or edit it yourself.";

    public async Task<Result<PlanResponse>> Handle(CreatePlanCommand request, CancellationToken cancellationToken)
    {
        var body = request.Body;
        if (await db.Plans.CountAsync(p => p.UserId == request.UserId, cancellationToken).ConfigureAwait(false) >= Plan.MaxPerUser) return PlannerErrors.TooManyPlans;
        if (await places.GuideAsync(body.Place!, cancellationToken).ConfigureAwait(false) is not { } guide) return PlannerErrors.UnknownPlace;

        var plan = new Plan(Ids.New())
        {
            UserId = request.UserId,
            DestinationSlug = guide.Place.Slug,
            DestinationName = guide.Place.Name,
            CountryName = guide.Place.CountryName,
            StartDate = body.StartDate,
            DayCount = body.Days,
            Travellers = body.Travellers,
            Budget = body.Budget,
            Currency = body.Currency!,
            Pace = body.Pace!,
            Interests = [.. (body.Interests ?? []).Distinct()],
            Notes = string.IsNullOrWhiteSpace(body.Notes) ? null : body.Notes.Trim(),
        };

        Itinerary? itinerary = null;
        if (body.UseAi)
        {
            var answer = await workflow.RunAsync(plan, guide, cancellationToken).ConfigureAwait(false);
            if (!answer.IsSuccess) return answer.Error;
            itinerary = answer.Value.Itinerary;
            if (itinerary is not null) plan.Steps = PlanStore.Write(answer.Value.Steps);
        }

        db.Plans.Add(plan);
        if (body.UseAi && itinerary is null) store.Say(plan, false, FellBack);
        store.Revise(
            plan,
            itinerary ?? CataloguePlanner.Build(guide, plan.DayCount, plan.Pace, plan.Interests),
            itinerary is null ? RevisionSources.Catalogue : RevisionSources.Ai);
        return await store.SaveAsync(plan, cancellationToken).ConfigureAwait(false);
    }
}

// ---- Read ----

internal sealed record ListPlansQuery(Guid UserId) : IRequest<IReadOnlyList<PlanSummaryResponse>>;

internal sealed class ListPlansHandler(PlannerDbContext db) : IRequestHandler<ListPlansQuery, IReadOnlyList<PlanSummaryResponse>>
{
    public async Task<Result<IReadOnlyList<PlanSummaryResponse>>> Handle(ListPlansQuery request, CancellationToken cancellationToken) =>
        await db.Plans.AsNoTracking().Where(p => p.UserId == request.UserId).OrderByDescending(p => p.UpdatedAt)
            .Select(p => new PlanSummaryResponse(p.Id, p.DestinationName, p.CountryName, p.StartDate, p.DayCount, p.Revisions.Any(r => r.Source == RevisionSources.Ai), p.SavedTripId != null, p.UpdatedAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
}

internal sealed record GetPlanQuery(Guid UserId, Guid PlanId) : IRequest<PlanResponse>;

internal sealed class GetPlanHandler(PlannerDbContext db, PlanStore store) : IRequestHandler<GetPlanQuery, PlanResponse>
{
    public async Task<Result<PlanResponse>> Handle(GetPlanQuery request, CancellationToken cancellationToken)
    {
        var plan = await db.Plans.AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.PlanId && p.UserId == request.UserId, cancellationToken).ConfigureAwait(false);
        return plan is null ? PlannerErrors.NotFound : await store.DescribeAsync(plan, cancellationToken).ConfigureAwait(false);
    }
}

// ---- Change by chat ----

internal sealed record ChatCommand(Guid UserId, Guid PlanId, ChatRequest Body) : IRequest<PlanResponse>;

internal sealed class ChatValidator : AbstractValidator<ChatCommand>
{
    public ChatValidator() =>
        RuleFor(x => x.Body.Text).NotEmpty().WithMessage("Say what you’d like to change.").MaximumLength(PlanMessage.MaxText).OverridePropertyName("text");
}

internal sealed class ChatHandler(PlannerDbContext db, PlanStore store, PlannerAi ai, IPlaceDirectory places) : IRequestHandler<ChatCommand, PlanResponse>
{
    public const string NothingChanged = "I couldn’t make that change, so your plan is as it was. Try naming the day and the item.";

    public async Task<Result<PlanResponse>> Handle(ChatCommand request, CancellationToken cancellationToken)
    {
        var loaded = await store.LoadAsync(request.UserId, request.PlanId, request.Body.Revision, cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess) return loaded.Error;
        var plan = loaded.Value;
        if (plan.CurrentRevision >= Plan.MaxRevisions) return PlannerErrors.TooManyChanges;
        if (await places.GuideAsync(plan.DestinationSlug, cancellationToken).ConfigureAwait(false) is not { } guide) return PlannerErrors.UnknownPlace;

        var text = request.Body.Text!.Trim();
        var before = await store.ReadAsync(plan.Id, plan.CurrentRevision, cancellationToken).ConfigureAwait(false);
        var history = await db.Messages.AsNoTracking().Where(m => m.PlanId == plan.Id)
            .OrderByDescending(m => m.CreatedAt).ThenByDescending(m => m.Id).Take(10).ToListAsync(cancellationToken).ConfigureAwait(false);
        history.Reverse();
        var answer = await ai.EditAsync(plan, before, guide, history, text, cancellationToken).ConfigureAwait(false);
        if (!answer.IsSuccess) return answer.Error;

        var operations = (answer.Value.Operations ?? []).Take(PlannerAi.MaxOperations).ToList();
        var after = ItineraryRules.Apply(before, operations, guide);
        var changed = ItineraryRules.Compare(before, after).Count > 0;
        if (changed) store.Revise(plan, after, RevisionSources.Ai);

        // A model may say it did something it did not do; the person is told what really happened.
        var reply = operations.Count > 0 && !changed ? NothingChanged : ItineraryRules.Text(answer.Value.Reply, PlanMessage.MaxText) ?? "Done.";
        store.Say(plan, true, text);
        store.Say(plan, false, reply);
        return await store.SaveAsync(plan, cancellationToken).ConfigureAwait(false);
    }
}

// ---- Change by hand ----

internal sealed record EditPlanCommand(Guid UserId, Guid PlanId, EditRequest Body) : IRequest<PlanResponse>;

internal sealed class EditPlanValidator : AbstractValidator<EditPlanCommand>
{
    public EditPlanValidator()
    {
        RuleFor(x => x.Body.Operation).NotNull().OverridePropertyName("operation");
        When(x => x.Body.Operation is not null, () =>
        {
            RuleFor(x => x.Body.Operation!.Op).Must(o => o is "add" or "replace" or "remove" or "move" or "title").WithMessage("Unknown change.").OverridePropertyName("op");
            RuleFor(x => x.Body.Operation!.Title).MaximumLength(Itinerary.MaxTitle).OverridePropertyName("title");
            When(x => x.Body.Operation!.Op is "add" or "replace", () =>
            {
                RuleFor(x => x.Body.Operation!.Title).NotEmpty().WithMessage("Say what you’re planning.").OverridePropertyName("title");
                RuleFor(x => x.Body.Operation!.Kind).Must(k => k is not null && Itinerary.Kinds.Contains(k)).WithMessage("Choose a kind from the list.").OverridePropertyName("kind");
                RuleFor(x => x.Body.Operation!.StartTime).Must(IsTime).WithMessage("Use a time such as 09:30.").OverridePropertyName("startTime");
                RuleFor(x => x.Body.Operation!.EndTime).Must(IsTime).WithMessage("Use a time such as 09:30.").OverridePropertyName("endTime");
                RuleFor(x => x.Body.Operation!).Must(o => string.IsNullOrEmpty(o.EndTime) || !IsTime(o.EndTime) || ItineraryRules.Time(o.EndTime) > ItineraryRules.Time(o.StartTime))
                    .WithMessage("The end must be after the start.").OverridePropertyName("endTime");
                RuleFor(x => x.Body.Operation!.Place).MaximumLength(Itinerary.MaxPlace).OverridePropertyName("place");
                RuleFor(x => x.Body.Operation!.Notes).MaximumLength(Itinerary.MaxNotes).OverridePropertyName("notes");
                RuleFor(x => x.Body.Operation!.EstimatedCost).InclusiveBetween(0, Itinerary.MaxCost).When(x => x.Body.Operation!.EstimatedCost is not null)
                    .WithMessage("Enter a cost of zero or more.").OverridePropertyName("estimatedCost");
            });
        });
    }

    private static bool IsTime(string? value) => string.IsNullOrEmpty(value) || ItineraryRules.Time(value) is not null;
}

internal sealed class EditPlanHandler(PlanStore store, IPlaceDirectory places) : IRequestHandler<EditPlanCommand, PlanResponse>
{
    public async Task<Result<PlanResponse>> Handle(EditPlanCommand request, CancellationToken cancellationToken)
    {
        var loaded = await store.LoadAsync(request.UserId, request.PlanId, request.Body.Revision, cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess) return loaded.Error;
        var plan = loaded.Value;
        if (plan.CurrentRevision >= Plan.MaxRevisions) return PlannerErrors.TooManyChanges;
        if (await places.GuideAsync(plan.DestinationSlug, cancellationToken).ConfigureAwait(false) is not { } guide) return PlannerErrors.UnknownPlace;

        var before = await store.ReadAsync(plan.Id, plan.CurrentRevision, cancellationToken).ConfigureAwait(false);
        var op = request.Body.Operation!;
        if (op.Op is "replace" or "remove" or "move" && !before.Days.Any(d => d.Items.Any(i => i.Id == op.ItemId))) return PlannerErrors.ItemNotFound;
        if (op.Op is "add" or "move" or "title" || op is { Op: "replace", Day: not null })
        {
            if (op.Day is not { } day || day < 1 || day > before.Days.Count) return PlannerErrors.Invalid("day", "Choose a day of this plan.");
            var target = before.Days[day - 1].Items;
            if (op.Op != "title" && target.Count >= Itinerary.MaxItemsPerDay && !target.Any(i => i.Id == op.ItemId)) return PlannerErrors.DayFull;
        }

        var after = ItineraryRules.Apply(before, [op], guide);
        if (ItineraryRules.Compare(before, after).Count > 0) store.Revise(plan, after, RevisionSources.Person);
        return await store.SaveAsync(plan, cancellationToken).ConfigureAwait(false);
    }
}

internal sealed record UndoCommand(Guid UserId, Guid PlanId, UndoRequest Body) : IRequest<PlanResponse>;

internal sealed class UndoHandler(PlanStore store) : IRequestHandler<UndoCommand, PlanResponse>
{
    public async Task<Result<PlanResponse>> Handle(UndoCommand request, CancellationToken cancellationToken)
    {
        var loaded = await store.LoadAsync(request.UserId, request.PlanId, request.Body.Revision, cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess) return loaded.Error;
        var plan = loaded.Value;
        if (plan.CurrentRevision >= Plan.MaxRevisions) return PlannerErrors.TooManyChanges;
        if (await store.PreviousAsync(plan, cancellationToken).ConfigureAwait(false) is not { } previous) return PlannerErrors.NothingToUndo;

        var now = await store.ReadAsync(plan.Id, plan.CurrentRevision, cancellationToken).ConfigureAwait(false);
        var restored = await store.ReadAsync(plan.Id, previous, cancellationToken).ConfigureAwait(false);
        // Ids given out since then stay used, so an id always means the same item.
        store.Revise(plan, restored with { NextId = Math.Max(restored.NextId, now.NextId) }, RevisionSources.Undo, previous);
        return await store.SaveAsync(plan, cancellationToken).ConfigureAwait(false);
    }
}

// ---- Save to My Trips, delete ----

internal sealed record SaveTripCommand(Guid UserId, Guid PlanId, SaveTripRequest Body) : IRequest<SavedTripResponse>;

internal sealed class SaveTripHandler(PlanStore store, ITripDrafts trips) : IRequestHandler<SaveTripCommand, SavedTripResponse>
{
    public async Task<Result<SavedTripResponse>> Handle(SaveTripCommand request, CancellationToken cancellationToken)
    {
        var loaded = await store.LoadAsync(request.UserId, request.PlanId, request.Body.Revision, cancellationToken).ConfigureAwait(false);
        if (!loaded.IsSuccess) return loaded.Error;
        var plan = loaded.Value;

        // Saving the same plan twice opens the trip it already made; a changed plan makes a new trip, never overwriting one.
        if (plan.SavedTripId is { } existing && plan.SavedRevision == plan.CurrentRevision && await trips.ExistsAsync(request.UserId, existing, cancellationToken).ConfigureAwait(false))
        {
            return new SavedTripResponse(existing);
        }

        var itinerary = await store.ReadAsync(plan.Id, plan.CurrentRevision, cancellationToken).ConfigureAwait(false);
        var title = string.IsNullOrWhiteSpace(request.Body.Title) ? $"Trip to {plan.DestinationName}" : request.Body.Title.Trim();
        var draft = new TripDraft(title, plan.StartDate, plan.Currency, plan.DestinationSlug, request.Body.TimeZone,
            [.. itinerary.Days.Select(d => new TripDraftDay(d.Title, [.. d.Items.Select(i => new TripDraftActivity(i.Title, i.Kind, i.StartTime, i.EndTime, i.Place, i.EstimatedCost, i.Notes))]))]);
        var created = await trips.CreateAsync(request.UserId, draft, cancellationToken).ConfigureAwait(false);
        if (!created.IsSuccess) return created.Error;

        plan.SavedTripId = created.Value;
        plan.SavedRevision = plan.CurrentRevision;
        var saved = await store.SaveAsync(plan, CancellationToken.None).ConfigureAwait(false); // the trip exists now, so remember it
        return saved.IsSuccess ? new SavedTripResponse(created.Value) : saved.Error;
    }
}

internal sealed record DeletePlanCommand(Guid UserId, Guid PlanId) : IRequest<Unit>;

internal sealed class DeletePlanHandler(PlannerDbContext db) : IRequestHandler<DeletePlanCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeletePlanCommand request, CancellationToken cancellationToken) =>
        await db.Plans.Where(p => p.Id == request.PlanId && p.UserId == request.UserId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false) == 0
            ? PlannerErrors.NotFound
            : Unit.Value;
}
