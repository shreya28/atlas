using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Notifications.Domain;

/// <summary>One line in a person's notification list. Kept for <see cref="KeepDays"/> days.</summary>
public sealed class Notification : Entity<Guid>
{
    public const int MaxText = 300;
    public const int KeepDays = 90;

    public Notification(Guid id)
        : base(id)
    {
    }

    public Guid UserId { get; set; }

    /// <summary>Whose action this reports. The row goes when either account is deleted.</summary>
    public Guid? ActorId { get; set; }

    public required string Kind { get; set; }

    public required string Text { get; set; }

    /// <summary>A path inside Atlas, such as <c>/trips/…</c>.</summary>
    public string? Link { get; set; }

    public string? GroupKey { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}
