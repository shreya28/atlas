using Atlas.Infrastructure.Persistence.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Atlas.Infrastructure.Email;

/// <summary>Degraded when an email has waited for half an hour: people can't confirm accounts or reset passwords then.</summary>
internal sealed class EmailHealthCheck(PlatformDbContext db, TimeProvider clock) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var before = clock.GetUtcNow() - TimeSpan.FromMinutes(30);
        var waiting = await db.QueuedEmails.CountAsync(e => e.CreatedAt < before, cancellationToken).ConfigureAwait(false);
        return waiting == 0 ? HealthCheckResult.Healthy() : HealthCheckResult.Degraded($"{waiting} emails have waited for more than 30 minutes.");
    }
}
