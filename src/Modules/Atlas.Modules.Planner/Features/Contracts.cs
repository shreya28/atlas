using Atlas.Modules.Planner.Domain;
using Atlas.SharedKernel.Results;

namespace Atlas.Modules.Planner.Features;

internal sealed record PlannerStatusResponse(bool HasConsent, string NoticeVersion, int AiRequestsLeft, int AiRequestsPerDay);

internal sealed record ConsentRequest(bool IsAdult, string? NoticeVersion);

internal sealed record CreatePlanRequest(
    string? Place,
    DateOnly StartDate,
    int Days,
    int Travellers,
    decimal? Budget,
    string? Currency,
    string? Pace,
    IReadOnlyList<string>? Interests,
    string? Notes,
    bool UseAi);

/// <summary>Every change names the revision it was made against, so nobody overwrites a change they have not seen.</summary>
internal sealed record ChatRequest(int Revision, string? Text);

internal sealed record EditRequest(int Revision, PlanOperation? Operation);

internal sealed record UndoRequest(int Revision);

internal sealed record SaveTripRequest(int Revision, string? Title, string? TimeZone);

internal sealed record SavedTripResponse(Guid TripId);

internal sealed record PlanSummaryResponse(Guid Id, string Place, string Country, DateOnly StartDate, int Days, bool UsesAi, bool Saved, DateTimeOffset UpdatedAt);

internal sealed record PlanDayResponse(int Number, DateOnly Date, string? Title, IReadOnlyList<PlanItem> Items);

internal sealed record PlanMessageResponse(Guid Id, bool FromPerson, string Text, DateTimeOffset CreatedAt);

/// <summary>What was looked up or checked for the first version of a plan by AI. Outcome: done, skipped, failed or timedOut.</summary>
internal sealed record PlanStepResponse(string Name, string Outcome, string? Detail);

internal sealed record PlanResponse(
    Guid Id,
    string PlaceSlug,
    string Place,
    string Country,
    DateOnly StartDate,
    int Travellers,
    decimal? Budget,
    string Currency,
    string Pace,
    IReadOnlyList<string> Interests,
    string? Notes,
    int Revision,
    string StartedAs,
    bool UsesAi,
    bool CanUndo,
    string Summary,
    decimal EstimatedTotal,
    IReadOnlyList<PlanDayResponse> Days,
    IReadOnlyList<PlanChange> Changes,
    IReadOnlyList<PlanMessageResponse> Messages,
    Guid? TripId,
    bool TripIsCurrent,
    IReadOnlyList<PlanStepResponse> Steps);

internal static class PlannerErrors
{
    // Someone else's plan answers exactly like a missing one, so ids can't be probed.
    public static readonly Error NotFound = Error.NotFound("planner.not_found", "We couldn’t find that plan.");

    public static readonly Error ItemNotFound = Error.NotFound("planner.item_not_found", "That item is no longer in this plan.");

    public static readonly Error UnknownPlace = Error.NotFound("destinations.not_found", "We couldn’t find that place.");

    public static readonly Error Changed = Error.Conflict("planner.changed", "This plan was changed somewhere else, perhaps in another tab. Reload to see the latest version, then try again.");

    public static readonly Error ConsentNeeded = Error.Conflict("planner.consent_needed", "Read and accept the AI notice first, or make a plan without AI.");

    public static readonly Error TooManyPlans = Error.Conflict("planner.limit", $"You can keep up to {Plan.MaxPerUser} plans. Delete an old one to make another.");

    public static readonly Error TooManyChanges = Error.Conflict("planner.changes_full", "This plan has reached its limit of changes. Save it to My Trips to keep editing.");

    public static readonly Error DayFull = Error.Conflict("planner.day_full", $"A day in a plan can hold up to {Itinerary.MaxItemsPerDay} items.");

    public static readonly Error NothingToUndo = Error.Conflict("planner.nothing_to_undo", "There is nothing to undo.");

    public static readonly Error AiUnavailable = Error.Unavailable("planner.ai_unavailable", "No AI service could answer just now, so your plan hasn’t changed. Try again in a few minutes, or edit the plan yourself.");

    public static Error DailyLimit(int perDay) => Error.Conflict("planner.daily_limit", $"You’ve used your {perDay} AI requests for the last 24 hours. You can still edit plans yourself, or make one without AI.");

    public static Error Invalid(string field, string message) => Error.Validation(new Dictionary<string, string[]> { [field] = [message] });
}
