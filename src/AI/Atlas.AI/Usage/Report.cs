using System.Text.Json;
using Atlas.AI.Configuration;
using Atlas.AI.Persistence;
using Atlas.AI.Registry;
using Atlas.AI.Resilience;
using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;

namespace Atlas.AI.Usage;

/// <param name="MedianMs">Of answered requests, over all their tries; null if none was answered.</param>
/// <param name="CostUnknown">Paid calls that didn't say what they used, so the cost is higher than shown.</param>
public sealed record UsageTotals(int Requests, int Answered, int Cancelled, int Fallbacks, double? MedianMs, double? P95Ms, long InputTokens, long OutputTokens, decimal CostUsd, int CostUnknown);

public sealed record UsageDay(DateOnly Day, int Answered, int Failed);

public sealed record ModelUsage(string Provider, string Model, int Calls, int Succeeded, double? MedianMs, double? P95Ms, long InputTokens, long OutputTokens, decimal CostUsd);

public sealed record TaskUsage(string Task, int Requests, int Answered, double? P95Ms);

public sealed record FailureCount(string Outcome, string? Provider, int Calls);

/// <param name="State">Ready, or why the model isn't used right now.</param>
/// <param name="CallsToday">Counted by this server since it started or since midnight UTC.</param>
public sealed record ModelNow(string Provider, string Model, string State, int CallsToday, int? DailyLimit);

/// <param name="SpentUsd">This month: settled costs plus the worst case of calls that aren't settled.</param>
public sealed record SpendNow(string Provider, decimal SpentUsd, decimal BudgetUsd);

public sealed record AiUsageResponse(
    DateOnly From,
    DateOnly To,
    int KeptForDays,
    UsageTotals Totals,
    IReadOnlyList<UsageDay> Days,
    IReadOnlyList<ModelUsage> Models,
    IReadOnlyList<TaskUsage> Tasks,
    IReadOnlyList<FailureCount> Failures,
    IReadOnlyList<ModelNow> Now,
    IReadOnlyList<SpendNow> Spend);

public sealed record ScenarioResult(string Scenario, string? Provider, string? Model, string Outcome, long LatencyMs, IReadOnlyDictionary<string, double> Scores);

/// <param name="Averages">Each score over the scenarios that have it.</param>
public sealed record EvaluationRun(Guid Id, string Suite, DateTimeOffset At, int Answered, IReadOnlyDictionary<string, double> Averages, IReadOnlyList<ScenarioResult> Scenarios);

internal sealed record AiUsageQuery(int Days, string? Task, string? Model) : IRequest<AiUsageResponse>;

/// <summary>
/// Works everything out from ai.usage_records when asked. With a model chosen, the request figures cover every request that tried
/// that model, and the call figures only the calls to it.
/// </summary>
internal sealed class AiUsageHandler(AiDbContext db, IModelRegistry registry, ProviderHealth health, IOptionsMonitor<AiOptions> options, TimeProvider clock) : IRequestHandler<AiUsageQuery, AiUsageResponse>
{
    private const string Chosen = """
        WITH calls AS (
          SELECT * FROM ai.usage_records
          WHERE at >= @from AND (@task::text IS NULL OR task = @task) AND (@provider::text IS NULL OR (provider = @provider AND model = @model))),
        requests AS (
          SELECT f.task, f.at, f.outcome, f.was_fallback, (SELECT sum(a.latency_ms) FROM ai.usage_records a WHERE a.request_id = f.request_id) AS ms
          FROM ai.usage_records f WHERE f.is_final AND f.at >= @from AND f.request_id IN (SELECT request_id FROM calls))

        """;

    public async Task<Result<AiUsageResponse>> Handle(AiUsageQuery request, CancellationToken cancellationToken)
    {
        if (request.Days is < 1 or > UsageWriter.KeepDays) return Invalid("days", $"Choose 1 to {UsageWriter.KeepDays} days.");
        var chosen = request.Model?.Split('/', 2);
        if (chosen is { Length: not 2 }) return Invalid("model", "Give the model as provider/model.");

        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var first = today.AddDays(1 - request.Days);
        var from = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

        // One picture of the table for all the figures, so they agree with each other.
        var strategy = db.Database.CreateExecutionStrategy();
        var (totals, days, models, tasks, failures) = await strategy.ExecuteAsync(async () =>
        {
            var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken).ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                return (
                    (await Rows<UsageTotals>("""
                        SELECT count(*)::int AS requests, count(*) FILTER (WHERE outcome = 'Success')::int AS answered, count(*) FILTER (WHERE outcome = 'Cancelled')::int AS cancelled,
                          count(*) FILTER (WHERE outcome = 'Success' AND was_fallback)::int AS fallbacks,
                          percentile_cont(0.5) WITHIN GROUP (ORDER BY ms) FILTER (WHERE outcome = 'Success') AS median_ms,
                          percentile_cont(0.95) WITHIN GROUP (ORDER BY ms) FILTER (WHERE outcome = 'Success') AS p95ms,
                          (SELECT coalesce(sum(input_tokens), 0)::bigint FROM calls) AS input_tokens, (SELECT coalesce(sum(output_tokens), 0)::bigint FROM calls) AS output_tokens,
                          (SELECT coalesce(sum(cost_usd), 0) FROM calls) AS cost_usd, (SELECT count(*)::int FROM calls WHERE provider IS NOT NULL AND cost_usd IS NULL) AS cost_unknown
                        FROM requests
                        """).ConfigureAwait(false)).Single(),
                    await Rows<UsageDay>("""
                        SELECT (at AT TIME ZONE 'UTC')::date AS day, count(*) FILTER (WHERE outcome = 'Success')::int AS answered, count(*) FILTER (WHERE outcome NOT IN ('Success', 'Cancelled'))::int AS failed
                        FROM requests GROUP BY 1 ORDER BY 1
                        """).ConfigureAwait(false),
                    await Rows<ModelUsage>("""
                        SELECT provider, model, count(*)::int AS calls, count(*) FILTER (WHERE outcome = 'Success')::int AS succeeded,
                          percentile_cont(0.5) WITHIN GROUP (ORDER BY latency_ms) FILTER (WHERE outcome = 'Success') AS median_ms,
                          percentile_cont(0.95) WITHIN GROUP (ORDER BY latency_ms) FILTER (WHERE outcome = 'Success') AS p95ms,
                          coalesce(sum(input_tokens), 0)::bigint AS input_tokens, coalesce(sum(output_tokens), 0)::bigint AS output_tokens, coalesce(sum(cost_usd), 0) AS cost_usd
                        FROM calls WHERE provider IS NOT NULL GROUP BY provider, model ORDER BY calls DESC, provider, model
                        """).ConfigureAwait(false),
                    await Rows<TaskUsage>("""
                        SELECT task, count(*)::int AS requests, count(*) FILTER (WHERE outcome = 'Success')::int AS answered,
                          percentile_cont(0.95) WITHIN GROUP (ORDER BY ms) FILTER (WHERE outcome = 'Success') AS p95ms
                        FROM requests GROUP BY task ORDER BY requests DESC, task
                        """).ConfigureAwait(false),
                    await Rows<FailureCount>("""
                        SELECT outcome, provider, count(*)::int AS calls FROM calls WHERE outcome NOT IN ('Success', 'Cancelled')
                        GROUP BY outcome, provider ORDER BY calls DESC, outcome, provider
                        """).ConfigureAwait(false));
            }
        }).ConfigureAwait(false);

        var month = new DateOnly(today.Year, today.Month, 1);
        var spent = await db.Spend.AsNoTracking().Where(s => s.Month == month).ToDictionaryAsync(s => s.Provider, s => s.SpentUsd, cancellationToken).ConfigureAwait(false);
        var providers = options.CurrentValue.Providers;
        var known = await registry.GetModelsAsync(cancellationToken).ConfigureAwait(false);
        var byDay = days.ToDictionary(d => d.Day);
        return new AiUsageResponse(
            first, today, UsageWriter.KeepDays, totals,
            [.. Enumerable.Range(0, request.Days).Select(first.AddDays).Select(d => byDay.GetValueOrDefault(d) ?? new UsageDay(d, 0, 0))],
            models, tasks, failures,
            [.. known.Where(m => m.Status is ModelStatus.Active or ModelStatus.Degraded).OrderBy(m => m.Provider, StringComparer.Ordinal).ThenBy(m => m.Priority)
                .Select(m => new ModelNow(m.Provider, m.ModelId, StateOf(m, providers.GetValueOrDefault(m.Provider)), health.CallsToday(m.Provider, m.ModelId), m.RequestsPerDay ?? providers.GetValueOrDefault(m.Provider)?.RequestsPerDay))],
            [.. providers.Where(p => p.Value.RequiresBudget).Select(p => new SpendNow(p.Key, spent.GetValueOrDefault(p.Key), p.Value.MonthlyBudgetUsd))]);

#pragma warning disable EF1003 // Both parts are constants in this file; what was asked for goes in as parameters.
        Task<List<T>> Rows<T>(string sql) => db.Database.SqlQueryRaw<T>(
            Chosen + sql,
            new NpgsqlParameter("from", from),
            new NpgsqlParameter("task", (object?)request.Task ?? DBNull.Value),
            new NpgsqlParameter("provider", (object?)chosen?[0] ?? DBNull.Value),
            new NpgsqlParameter("model", (object?)chosen?[1] ?? DBNull.Value)).ToListAsync(cancellationToken);
#pragma warning restore EF1003
    }

    private static Error Invalid(string field, string message) => Error.Validation(new Dictionary<string, string[]> { [field] = [message] });

    private string StateOf(ModelRecord model, AiProviderOptions? provider)
    {
        if (provider is not { Enabled: true }) return "SwitchedOff";
        if (provider is { RequiresBudget: true, MonthlyBudgetUsd: <= 0, FreeAllowanceVerified: false }) return "NeedsBudget";
        if (!provider.IsLocal && string.IsNullOrWhiteSpace(provider.ApiKey)) return "NoKey";
        return health.Unavailable(model.Provider, model)?.ToString() ?? "Ready";
    }
}

internal sealed record EvaluationsQuery : IRequest<IReadOnlyList<EvaluationRun>>;

internal sealed class EvaluationsHandler(AiDbContext db) : IRequestHandler<EvaluationsQuery, IReadOnlyList<EvaluationRun>>
{
    private const int Runs = 10;

    public async Task<Result<IReadOnlyList<EvaluationRun>>> Handle(EvaluationsQuery request, CancellationToken cancellationToken)
    {
        var latest = await db.EvaluationResults.GroupBy(r => r.RunId).Select(g => new { Id = g.Key, At = g.Max(r => r.At) })
            .OrderByDescending(g => g.At).Take(Runs).Select(g => g.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var rows = await db.EvaluationResults.AsNoTracking().Where(r => latest.Contains(r.RunId)).OrderBy(r => r.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.GroupBy(r => r.RunId).Select(g =>
        {
            var scenarios = g.Select(r => new ScenarioResult(r.Scenario, r.Provider, r.Model, r.Outcome, r.LatencyMs, JsonSerializer.Deserialize<Dictionary<string, double>>(r.Scores)!)).ToList();
            var averages = scenarios.SelectMany(s => s.Scores).GroupBy(s => s.Key).ToDictionary(s => s.Key, s => s.Average(x => x.Value));
            return new EvaluationRun(g.Key, g.First().Suite, g.First().At, scenarios.Count(s => s.Outcome == UsageRecord.Success), averages, scenarios);
        }).OrderByDescending(r => r.At).ToList();
    }
}

internal static class AiAdminEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var admin = api.MapGroup("/admin/ai").WithTags("Admin").RequireAuthorization(AdminRules.Policy);
        admin.MapGet("/usage", async (int? days, string? task, string? model, ISender sender, CancellationToken ct) =>
            (await sender.Send(new AiUsageQuery(days ?? 7, string.IsNullOrWhiteSpace(task) ? null : task, string.IsNullOrWhiteSpace(model) ? null : model), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("AI requests, calls, failures, speed, tokens and cost. Days are in UTC. For admins.");
        admin.MapGet("/evaluations", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new EvaluationsQuery(), ct).ConfigureAwait(false)).ToHttpResult())
            .WithSummary("The last ten quality evaluations. For admins.");
    }
}
