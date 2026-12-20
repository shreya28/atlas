namespace Atlas.SharedKernel.Auditing;

/// <summary>Records security-relevant actions in <c>platform.audit_logs</c>. Never pass personal data in <c>details</c>.</summary>
public interface IAuditTrail
{
    Task RecordAsync(string action, Guid? actorId, string entityType, string? entityId, object? details = null, CancellationToken cancellationToken = default);
}
