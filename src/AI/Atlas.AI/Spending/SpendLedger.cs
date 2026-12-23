using Atlas.AI.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.AI.Spending;

/// <summary>A row of ai.provider_spend: what a paid provider may have cost in one month (UTC), in US dollars.</summary>
public sealed class ProviderSpend
{
    public required string Provider { get; init; }

    /// <summary>The first day of the month.</summary>
    public DateOnly Month { get; init; }

    /// <summary>Settled costs plus the worst case of calls that have not been settled.</summary>
    public decimal SpentUsd { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }
}

/// <summary>Money set aside for one call.</summary>
public sealed record SpendReservation(string Provider, DateOnly Month, decimal AmountUsd);

/// <summary>
/// Keeps paid providers inside their monthly budget. The worst case is set aside before a call and corrected
/// afterwards, so calls running at the same time cannot overspend together. A call whose cost never becomes known
/// (a crash or a timeout) keeps its worst case: the ledger may count too much, never too little.
/// </summary>
public interface ISpendLedger
{
    /// <summary>Null when the amount no longer fits in the budget.</summary>
    Task<SpendReservation?> ReserveAsync(string provider, decimal worstCaseUsd, decimal monthlyBudgetUsd, CancellationToken cancellationToken);

    Task SettleAsync(SpendReservation reservation, decimal actualUsd, CancellationToken cancellationToken);
}

/// <summary>Used when no database is configured: nothing can be counted, so nothing may be spent.</summary>
internal sealed class NoSpendLedger : ISpendLedger
{
    public Task<SpendReservation?> ReserveAsync(string provider, decimal worstCaseUsd, decimal monthlyBudgetUsd, CancellationToken cancellationToken) =>
        Task.FromResult<SpendReservation?>(null);

    public Task SettleAsync(SpendReservation reservation, decimal actualUsd, CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>In PostgreSQL, so the count survives restarts and is shared by every app instance.</summary>
internal sealed class DatabaseSpendLedger(IServiceScopeFactory scopes, TimeProvider clock) : ISpendLedger
{
    public async Task<SpendReservation?> ReserveAsync(string provider, decimal worstCaseUsd, decimal monthlyBudgetUsd, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(worstCaseUsd);
        if (worstCaseUsd > monthlyBudgetUsd) return null;

        var now = clock.GetUtcNow();
        var month = new DateOnly(now.UtcDateTime.Year, now.UtcDateTime.Month, 1);
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
            // One statement: the row lock makes the check and the addition a single step.
            var rows = await db.Database.ExecuteSqlAsync($"""
                INSERT INTO ai.provider_spend AS s (provider, month, spent_usd, updated_at)
                VALUES ({provider}, {month}, {worstCaseUsd}, {now})
                ON CONFLICT (provider, month) DO UPDATE
                SET spent_usd = s.spent_usd + excluded.spent_usd, updated_at = excluded.updated_at
                WHERE s.spent_usd + excluded.spent_usd <= {monthlyBudgetUsd}
                """, cancellationToken).ConfigureAwait(false);
            return rows == 1 ? new(provider, month, worstCaseUsd) : null;
        }
    }

    public async Task SettleAsync(SpendReservation reservation, decimal actualUsd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reservation);
        ArgumentOutOfRangeException.ThrowIfNegative(actualUsd);
        var change = actualUsd - reservation.AmountUsd;
        var now = clock.GetUtcNow();
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
            await db.Database.ExecuteSqlAsync($"""
                UPDATE ai.provider_spend SET spent_usd = GREATEST(0, spent_usd + {change}), updated_at = {now}
                WHERE provider = {reservation.Provider} AND month = {reservation.Month}
                """, cancellationToken).ConfigureAwait(false);
        }
    }
}
