using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Planner.Domain;

/// <summary>What someone asked for, and where their plan stands. The plan itself is in the revisions.</summary>
internal sealed class Plan : Entity<Guid>, IAuditable
{
    public const int MaxPerUser = 100;
    public const int MaxRevisions = 300;
    public const int MaxNotes = 1000;
    public const int MaxTravellers = 20;

    public Plan(Guid id)
        : base(id)
    {
    }

    public Guid UserId { get; set; }

    public required string DestinationSlug { get; set; }

    public required string DestinationName { get; set; }

    public required string CountryName { get; set; }

    public DateOnly StartDate { get; set; }

    public int DayCount { get; set; }

    public int Travellers { get; set; }

    public decimal? Budget { get; set; }

    public required string Currency { get; set; }

    public required string Pace { get; set; }

    public string[] Interests { get; set; } = [];

    public string? Notes { get; set; }

    /// <summary>For a plan by AI: what was looked up and checked while it was made, as JSON.</summary>
    public string? Steps { get; set; }

    public int CurrentRevision { get; set; }

    public Guid? SavedTripId { get; set; }

    public int? SavedRevision { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Postgres <c>xmin</c>: two edits racing each other.</summary>
    public uint Version { get; set; }

    public List<PlanRevision> Revisions { get; } = [];

    public List<PlanMessage> Messages { get; } = [];
}

internal static class RevisionSources
{
    public const string Ai = "ai";
    public const string Catalogue = "catalogue";
    public const string Person = "person";
    public const string Undo = "undo";
}

/// <summary>One saved state of a plan. Revisions are only ever added, so any change can be undone.</summary>
internal sealed class PlanRevision
{
    public Guid PlanId { get; init; }

    public int Number { get; init; }

    public required string Source { get; init; }

    public int SchemaVersion { get; init; } = Itinerary.SchemaVersion;

    /// <summary>The <see cref="Itinerary"/> as JSON.</summary>
    public required string Payload { get; init; }

    /// <summary>For an undo: the revision whose state this one brings back. Lets repeated undos keep going further back.</summary>
    public int? RestoredFrom { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

internal sealed class PlanMessage : Entity<Guid>
{
    public const int MaxText = 1000;

    public PlanMessage(Guid id)
        : base(id)
    {
    }

    public Guid PlanId { get; init; }

    public bool FromPerson { get; init; }

    public required string Text { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>One AI request, for the daily limit and for usage totals. It holds no prompt and no answer.</summary>
internal sealed class AiUse : Entity<Guid>
{
    public const string Running = "Running";
    public const string Succeeded = "Succeeded";

    public AiUse(Guid id)
        : base(id)
    {
    }

    public Guid UserId { get; init; }

    public required string Task { get; init; }

    public DateTimeOffset At { get; init; }

    /// <summary>Running, Succeeded, Unusable (the plan broke the rules) or the gateway's failure category.</summary>
    public required string Outcome { get; set; }

    public string? Provider { get; set; }

    public string? Model { get; set; }

    public bool WasFallback { get; set; }

    public long? LatencyMs { get; set; }

    public long? InputTokens { get; set; }

    public long? OutputTokens { get; set; }
}

/// <summary>A person's answer to the AI notice. Withdrawing keeps the row, as proof of when consent was given and ended.</summary>
internal sealed class AiConsentRecord
{
    /// <summary>Raise this whenever the notice changes; everyone is then asked again.</summary>
    public const string CurrentNotice = "2026-12-23.2";

    public const string PlannerFeature = "planner";

    public Guid UserId { get; init; }

    public required string Feature { get; init; }

    public required string NoticeVersion { get; set; }

    public DateTimeOffset AcceptedAt { get; set; }

    public DateTimeOffset? WithdrawnAt { get; set; }

    public bool IsCurrent => WithdrawnAt is null && NoticeVersion == CurrentNotice;
}
