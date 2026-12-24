using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Registry;
using Atlas.AI.Routing;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Resilience;

/// <summary>
/// What the gateway has learnt about each provider and model since the app started: circuit breakers, rate-limit
/// cool-downs and request counts. It is kept in memory. After a restart, or with several app instances, a used-up
/// limit is noticed from the provider's own 429, which starts the cool-down again.
/// </summary>
public sealed partial class ProviderHealth(IOptionsMonitor<AiOptions> options, TimeProvider clock, ILogger<ProviderHealth> logger)
{
    /// <summary>This many Transient failures in a row, all within <see cref="FailureWindow"/>, open the circuit.</summary>
    internal const int FailuresToOpen = 5;

    internal static readonly TimeSpan FailureWindow = TimeSpan.FromSeconds(60);
    internal static readonly TimeSpan OpenFor = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan RateLimitCooldown = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan QuotaCooldown = TimeSpan.FromHours(1);
    internal static readonly TimeSpan MaxRateLimitCooldown = TimeSpan.FromHours(1);
    internal static readonly TimeSpan MaxQuotaCooldown = TimeSpan.FromHours(24);

    private readonly Lock gate = new();
    private readonly Dictionary<(string Provider, string Model), Circuit> circuits = [];
    private readonly Dictionary<(string Provider, string Model), Usage> usage = [];

    private sealed class Circuit
    {
        public Queue<DateTimeOffset> Failures { get; } = new();
        public DateTimeOffset? OpenUntil { get; set; }
        public bool TrialRunning { get; set; }
    }

    private sealed class Usage
    {
        public Queue<DateTimeOffset> LastMinute { get; } = new();
        public DateOnly Day { get; set; }
        public int Today { get; set; }
        public DateTimeOffset CoolingUntil { get; set; }
        public ExclusionReason CoolingReason { get; set; }
    }

    /// <summary>Why this model should not be called now, or null when it may be.</summary>
    public ExclusionReason? Unavailable(string provider, ModelRecord model)
    {
        ArgumentNullException.ThrowIfNull(model);
        lock (gate) return Check(provider, model, clock.GetUtcNow());
    }

    /// <summary>Calls started to this model since midnight UTC, or since the app started.</summary>
    public int CallsToday(string provider, string model)
    {
        lock (gate) return UsageFor((provider, model), clock.GetUtcNow()).Today;
    }

    /// <summary>
    /// Checks again and, if the model may be called, counts the request. Every successful start must be followed
    /// by one <see cref="Report"/> or <see cref="Abandon"/>.
    /// </summary>
    public ExclusionReason? TryStart(string provider, ModelRecord model)
    {
        ArgumentNullException.ThrowIfNull(model);
        lock (gate)
        {
            var now = clock.GetUtcNow();
            if (Check(provider, model, now) is { } reason) return reason;
            var circuit = CircuitFor(provider, model.ModelId);
            if (circuit.OpenUntil is not null) circuit.TrialRunning = true;
            foreach (var key in new[] { (provider, ""), (provider, model.ModelId) })
            {
                var used = UsageFor(key, now);
                used.LastMinute.Enqueue(now);
                used.Today++;
            }
            return null;
        }
    }

    /// <summary>Records how a call ended (null: it succeeded).</summary>
    public void Report(string provider, string model, AiErrorCategory? outcome, TimeSpan? retryAfter = null)
    {
        lock (gate)
        {
            var now = clock.GetUtcNow();
            var circuit = CircuitFor(provider, model);
            var wasTrial = circuit.TrialRunning;
            circuit.TrialRunning = false;
            switch (outcome)
            {
                case AiErrorCategory.Transient:
                    circuit.Failures.Enqueue(now);
                    while (now - circuit.Failures.Peek() > FailureWindow) circuit.Failures.Dequeue();
                    if (wasTrial || circuit.Failures.Count >= FailuresToOpen)
                    {
                        circuit.OpenUntil = now + OpenFor;
                        circuit.Failures.Clear();
                        LogOpened(logger, provider, model, (int)OpenFor.TotalSeconds);
                    }
                    break;
                case AiErrorCategory.RateLimited:
                    // A 429 can come from one model's upstream, so only that model waits.
                    Cool((provider, model), ExclusionReason.CoolingDown, Clamp(retryAfter ?? RateLimitCooldown, MaxRateLimitCooldown), now);
                    break;
                case AiErrorCategory.QuotaExhausted:
                    // Where all of a provider's models share one allowance, using it up stops them all.
                    var shared = options.CurrentValue.Providers.GetValueOrDefault(provider)?.SharedQuota == true;
                    Cool((provider, shared ? "" : model), ExclusionReason.QuotaUsedUp, Clamp(retryAfter ?? QuotaCooldown, MaxQuotaCooldown), now);
                    break;
                case AiErrorCategory.Auth:
                    break; // Says nothing about whether the service is up.
                default:
                    // It answered, even if the answer was no use, so the service is up.
                    if (circuit.OpenUntil is not null) LogClosed(logger, provider, model);
                    circuit.OpenUntil = null;
                    circuit.Failures.Clear();
                    break;
            }
        }
    }

    /// <summary>The call was given up for our own reasons (the caller left, or time ran out), so it proves nothing about the provider.</summary>
    public void Abandon(string provider, string model)
    {
        lock (gate) CircuitFor(provider, model).TrialRunning = false;
    }

    private ExclusionReason? Check(string provider, ModelRecord model, DateTimeOffset now)
    {
        var circuit = CircuitFor(provider, model.ModelId);
        // Once the wait is over, one trial call is let through at a time (half-open).
        if (circuit.OpenUntil is { } until && (now < until || circuit.TrialRunning)) return ExclusionReason.CircuitOpen;

        var limits = options.CurrentValue.Providers.GetValueOrDefault(provider);
        return Limited(UsageFor((provider, ""), now), limits?.RequestsPerMinute, limits?.RequestsPerDay, now)
            ?? Limited(UsageFor((provider, model.ModelId), now), model.RequestsPerMinute, model.RequestsPerDay, now);
    }

    private static ExclusionReason? Limited(Usage used, int? perMinute, int? perDay, DateTimeOffset now)
    {
        if (now < used.CoolingUntil) return used.CoolingReason;
        if (used.Today >= perDay) return ExclusionReason.QuotaUsedUp;
        if (used.LastMinute.Count >= perMinute) return ExclusionReason.CoolingDown;
        return null;
    }

    private void Cool((string Provider, string Model) key, ExclusionReason reason, TimeSpan wait, DateTimeOffset now)
    {
        var used = UsageFor(key, now);
        if (now + wait <= used.CoolingUntil) return;
        used.CoolingUntil = now + wait;
        used.CoolingReason = reason;
        LogCooling(logger, key.Provider, key.Model.Length == 0 ? "all models" : key.Model, reason, (long)wait.TotalSeconds);
    }

    private static TimeSpan Clamp(TimeSpan wait, TimeSpan max) =>
        wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > max ? max : wait;

    private Circuit CircuitFor(string provider, string model)
    {
        if (!circuits.TryGetValue((provider, model), out var circuit)) circuits[(provider, model)] = circuit = new();
        return circuit;
    }

    private Usage UsageFor((string Provider, string Model) key, DateTimeOffset now)
    {
        if (!usage.TryGetValue(key, out var used)) usage[key] = used = new();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        if (used.Day != today) (used.Day, used.Today) = (today, 0);
        while (used.LastMinute.TryPeek(out var oldest) && now - oldest >= TimeSpan.FromMinutes(1)) used.LastMinute.Dequeue();
        return used;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI circuit opened for {Provider}/{Model}: not called for {Seconds} s")]
    private static partial void LogOpened(ILogger logger, string provider, string model, int seconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "AI circuit closed for {Provider}/{Model}")]
    private static partial void LogClosed(ILogger logger, string provider, string model);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI {Provider} ({Model}) paused, {Reason}, for {Seconds} s")]
    private static partial void LogCooling(ILogger logger, string provider, string model, ExclusionReason reason, long seconds);
}
