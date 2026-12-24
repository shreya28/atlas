using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Microsoft.Extensions.Hosting;

/// <summary>Turns the health checks into the metric <c>atlas.health.status</c>, so that monitoring can raise an alert: 1 healthy, 0.5 degraded, 0 unhealthy.</summary>
internal sealed class HealthMetrics : IHealthCheckPublisher, IDisposable
{
    private readonly Meter _meter = new("Atlas.Health");
    private readonly ConcurrentDictionary<string, double> _status = new();

    public HealthMetrics() =>
        _meter.CreateObservableGauge("atlas.health.status", () => _status.Select(s => new Measurement<double>(s.Value, new KeyValuePair<string, object?>("check", s.Key))));

    public Task PublishAsync(HealthReport report, CancellationToken cancellationToken)
    {
        foreach (var (name, entry) in report.Entries)
        {
            _status[name] = entry.Status switch { HealthStatus.Healthy => 1, HealthStatus.Degraded => 0.5, _ => 0 };
        }

        return Task.CompletedTask;
    }

    public void Dispose() => _meter.Dispose();
}
