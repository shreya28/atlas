using System.Text.Json;
using Atlas.SharedKernel.Auditing;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Time;
using Microsoft.AspNetCore.Http;

namespace Atlas.Infrastructure.Persistence.Platform;

internal sealed class DbAuditTrail(PlatformDbContext db, IClock clock, IHttpContextAccessor http, IpHasher ipHasher) : IAuditTrail
{
    public async Task RecordAsync(string action, Guid? actorId, string entityType, string? entityId, object? details = null, CancellationToken cancellationToken = default)
    {
        db.AuditLogs.Add(new AuditLog
        {
            Id = Ids.New(),
            ActorId = actorId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Changes = details is null ? null : JsonSerializer.Serialize(details),
            IpHash = ipHasher.Hash(http.HttpContext?.Connection.RemoteIpAddress),
            At = clock.UtcNow,
        });
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
