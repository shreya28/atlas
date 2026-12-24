namespace Atlas.Infrastructure.Persistence.Platform;

/// <summary>Integration event awaiting dispatch (transactional outbox, ADR-0003).</summary>
public sealed class OutboxMessage
{
    public Guid Id { get; init; }

    public required string Type { get; init; }

    public required string Payload { get; init; }

    public DateTimeOffset OccurredAt { get; init; }

    public DateTimeOffset? ProcessedAt { get; set; }

    public int Attempts { get; set; }

    public string? Error { get; set; }
}

/// <summary>An email waiting to be sent, deleted once it is.</summary>
public sealed class QueuedEmail
{
    public Guid Id { get; init; }

    /// <summary>The whole message, encrypted with the data-protection keys.</summary>
    public required string Content { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset NextAttemptAt { get; init; }

    public int Attempts { get; init; }
}

/// <summary>Append-only record of security-relevant actions. Before/after JSON must already be redacted.</summary>
public sealed class AuditLog
{
    public Guid Id { get; init; }

    public Guid? ActorId { get; init; }

    public required string Action { get; init; }

    public required string EntityType { get; init; }

    public string? EntityId { get; init; }

    public string? Changes { get; init; }

    public string? IpHash { get; init; }

    public DateTimeOffset At { get; init; }
}

/// <summary>Stored response for an Idempotency-Key so a retried create does not run twice.</summary>
public sealed class IdempotencyKey
{
    public required string Key { get; init; }

    public Guid UserId { get; init; }

    public required string RequestHash { get; init; }

    public int StatusCode { get; init; }

    public string? ResponseBody { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }
}
