namespace Atlas.AI.Contracts;

/// <summary>How one invented scenario went. Scores run from 0 to 1; there are none if no AI answered, because that says nothing about quality.</summary>
public sealed record EvaluationScore(string Scenario, string? Provider, string? Model, string Outcome, long LatencyMs, IReadOnlyDictionary<string, double> Scores);

/// <summary>Keeps the results of quality evaluations for the admin dashboard. Scenarios are invented, so nothing personal is in them.</summary>
public interface IEvaluationLog
{
    Task SaveAsync(string suite, DateTimeOffset at, IReadOnlyList<EvaluationScore> results, CancellationToken cancellationToken);

    Task<DateTimeOffset?> LastAsync(string suite, CancellationToken cancellationToken);
}
