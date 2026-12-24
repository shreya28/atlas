using System.Text.Json;
using Atlas.AI.Contracts;
using Atlas.AI.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.AI.Usage;

internal sealed class EvaluationLog(AiDbContext db) : IEvaluationLog
{
    public async Task SaveAsync(string suite, DateTimeOffset at, IReadOnlyList<EvaluationScore> results, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(results);
        var run = Guid.CreateVersion7();
        db.EvaluationResults.AddRange(results.Select(r => new EvaluationResult
        {
            RunId = run,
            Suite = suite,
            At = at,
            Scenario = r.Scenario,
            Provider = r.Provider,
            Model = r.Model,
            Outcome = r.Outcome,
            LatencyMs = r.LatencyMs,
            Scores = JsonSerializer.Serialize(r.Scores),
        }));
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public Task<DateTimeOffset?> LastAsync(string suite, CancellationToken cancellationToken) =>
        db.EvaluationResults.Where(r => r.Suite == suite).MaxAsync(r => (DateTimeOffset?)r.At, cancellationToken);
}
