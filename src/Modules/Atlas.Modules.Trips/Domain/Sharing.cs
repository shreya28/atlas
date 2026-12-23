using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Trips.Domain;

public enum InvitationStatus
{
    Pending,
    Accepted,
    Declined,
    Revoked,
}

/// <summary>
/// An invitation to join a trip, sent to an email address. There is no secret in the link: only an account that has
/// confirmed this address can see or accept it, so a forwarded email lets nobody else in.
/// </summary>
public sealed class TripInvitation : Entity<Guid>
{
    /// <summary>People on a trip, counting open invitations.</summary>
    public const int MaxPeople = 20;

    /// <summary>Invitation emails one person can cause in 24 hours, so that Atlas cannot be used to send bulk mail.</summary>
    public const int MaxPerDay = 20;
    public const int ValidDays = 14;

    /// <summary>Addresses may belong to people without an account, so rows are deleted after this many days.</summary>
    public const int KeepDays = 30;

    public TripInvitation(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    /// <summary>Lower case and trimmed.</summary>
    public required string Email { get; set; }

    public TripRole Role { get; set; }

    public Guid InvitedBy { get; set; }

    public InvitationStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public static string Normalise(string email) => email.Trim().ToLowerInvariant();
}

/// <summary>Something a member suggests doing. Everyone votes; an owner or editor puts it on a day.</summary>
public sealed class TripIdea : Entity<Guid>
{
    public const int MaxPerTrip = 200;

    public TripIdea(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public Guid SuggestedBy { get; set; }

    public required string Title { get; set; }

    public required string Kind { get; set; }

    public string? Place { get; set; }

    public string? Notes { get; set; }

    /// <summary>The day it was put on. Set once; the activity made from it then lives its own life.</summary>
    public DateOnly? PlannedOn { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public uint Version { get; set; }

    public List<IdeaVote> Votes { get; } = [];
}

/// <summary>One person's vote on one idea: 1 for, -1 against. No row means no vote.</summary>
public sealed class IdeaVote
{
    public Guid IdeaId { get; set; }

    public Guid UserId { get; set; }

    public short Value { get; set; }
}

public sealed class TripMessage : Entity<Guid>
{
    public const int MaxLength = 2000;
    public const int MaxPerTrip = 5000;
    public const int MaxPerMinute = 20;

    public TripMessage(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public Guid AuthorId { get; set; }

    public required string Text { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
