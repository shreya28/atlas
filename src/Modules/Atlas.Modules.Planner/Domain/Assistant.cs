using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Planner.Domain;

/// <summary>One message between a person and the assistant of a trip. Only that person sees it.</summary>
internal sealed class AssistantMessage : Entity<Guid>
{
    public const int MaxText = 1000;

    public AssistantMessage(Guid id)
        : base(id)
    {
    }

    public Guid UserId { get; init; }

    public Guid TripId { get; init; }

    public bool FromPerson { get; init; }

    public required string Text { get; init; }

    /// <summary>What the answer is based on: a JSON list of short descriptions.</summary>
    public string Sources { get; init; } = "[]";

    public DateTimeOffset CreatedAt { get; init; }

    public List<AssistantProposal> Proposals { get; } = [];
}

internal static class ProposalStatus
{
    public const string Pending = "pending";
    public const string Applied = "applied";
    public const string Dismissed = "dismissed";

    /// <summary>Confirmed, but the trip had moved on or the change broke a rule. Nothing was changed.</summary>
    public const string Failed = "failed";
}

/// <summary>
/// A change that the assistant suggests. It does nothing until the person confirms it, and then does exactly what is stored
/// here: the AI has no part in it any more.
/// </summary>
internal sealed class AssistantProposal : Entity<Guid>
{
    public AssistantProposal(Guid id)
        : base(id)
    {
    }

    public Guid MessageId { get; init; }

    public Guid UserId { get; init; }

    public Guid TripId { get; init; }

    public int Position { get; init; }

    public Guid? ItemId { get; init; }

    public uint? ItemVersion { get; init; }

    /// <summary>The <see cref="TripItemPlan"/> it changes or removes, as JSON; null when it adds one.</summary>
    public string? Before { get; init; }

    /// <summary>The <see cref="TripItemPlan"/> there will be, as JSON; null when it removes one.</summary>
    public string? After { get; init; }

    public string Status { get; set; } = ProposalStatus.Pending;

    public DateTimeOffset? DecidedAt { get; set; }
}
