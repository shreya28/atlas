namespace Atlas.Modules.Planner.Domain;

/// <summary>
/// One thing to do. <see cref="Id"/> stays the same through every edit, so changes can be shown exactly.
/// <see cref="Verified"/>: it names a sight in the Atlas catalogue. Everything else is only a suggestion to check.
/// </summary>
internal sealed record PlanItem(
    string Id,
    string Title,
    string Kind,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    string? Place,
    decimal? EstimatedCost,
    string? Notes,
    bool Verified);

internal sealed record PlanDay(string? Title, IReadOnlyList<PlanItem> Items);

/// <summary>A whole plan (schema version 1), stored as JSON for each revision. Item ids are never reused.</summary>
internal sealed record Itinerary(string Summary, IReadOnlyList<PlanDay> Days, int NextId)
{
    public const int SchemaVersion = 1;
    public const int MaxDays = 14;
    public const int MaxItemsPerDay = 12;
    public const int MaxTitle = 120;
    public const int MaxPlace = 160;
    public const int MaxNotes = 500;
    public const int MaxSummary = 600;
    public const decimal MaxCost = 9_999_999m;

    public static readonly IReadOnlyList<string> Kinds = ["sight", "food", "experience", "travel", "rest", "other"];

    public decimal EstimatedTotal => Days.SelectMany(d => d.Items).Sum(i => i.EstimatedCost ?? 0);
}

/// <summary>
/// One edit. The chat and the person's own edits use the same operations, so both go through the same checks.
/// add: day, title and any other field. update: itemId and only the fields that change. replace: itemId and every
/// field (an empty one is cleared), and a day to put it on another day. remove: itemId. move: itemId, day. title: day, title.
/// </summary>
internal sealed record PlanOperation(
    string Op,
    string? ItemId = null,
    int? Day = null,
    string? Title = null,
    string? Kind = null,
    string? StartTime = null,
    string? EndTime = null,
    string? Place = null,
    decimal? EstimatedCost = null,
    string? Notes = null);

/// <summary>What differs between two revisions, for highlighting. Type: added, removed, changed, moved or retitled.</summary>
public sealed record PlanChange(string Type, string? ItemId, string Title, int Day);
