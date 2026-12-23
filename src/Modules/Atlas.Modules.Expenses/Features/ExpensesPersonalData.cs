using Atlas.Modules.Expenses.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Privacy;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Expenses.Features;

/// <summary>
/// "Download my data" lists the expenses and payments a person is part of. Deleting the account can't delete those from
/// other people's trips without making their balances wrong, so there the person is replaced by a new random id that
/// leads nowhere, a different one on every trip.
/// </summary>
internal sealed class ExpensesPersonalData(ExpensesDbContext db) : IPersonalDataContributor
{
    public string Section => "expenses";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var currencies = await db.Ledgers.AsNoTracking().Where(l => db.Expenses.Any(e => e.TripId == l.TripId) || db.Settlements.Any(s => s.TripId == l.TripId))
            .Where(l => db.Expenses.Any(e => e.TripId == l.TripId && (e.PaidBy == userId || e.AddedBy == userId || e.Shares.Any(s => s.UserId == userId)))
                || db.Settlements.Any(s => s.TripId == l.TripId && (s.FromUser == userId || s.ToUser == userId || s.RecordedBy == userId)))
            .ToDictionaryAsync(l => l.TripId, l => l.Currency, cancellationToken).ConfigureAwait(false);
        var expenses = await db.Expenses.AsNoTracking().Include(e => e.Shares.Where(s => s.UserId == userId))
            .Where(e => e.PaidBy == userId || e.AddedBy == userId || e.Shares.Any(s => s.UserId == userId))
            .OrderBy(e => e.SpentOn).ToListAsync(cancellationToken).ConfigureAwait(false);
        var payments = await db.Settlements.AsNoTracking().Where(s => s.FromUser == userId || s.ToUser == userId || s.RecordedBy == userId)
            .OrderBy(s => s.PaidOn).ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            Expenses = expenses.Select(e => new
            {
                e.TripId, e.Description, e.Category, e.SpentOn, e.Amount, e.Currency, e.AmountInBase, BaseCurrency = currencies[e.TripId], e.Notes,
                YouPaid = e.PaidBy == userId, YouAdded = e.AddedBy == userId, YourShare = e.Shares.Select(s => (decimal?)s.AmountInBase).SingleOrDefault(),
            }),
            Payments = payments.Select(s => new
            {
                s.TripId, s.Amount, Currency = currencies[s.TripId], s.PaidOn,
                Direction = s.FromUser == userId ? "sent" : s.ToUser == userId ? "received" : "recorded for others",
            }),
        };
    }

    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        var trips = await db.Expenses.Where(e => e.PaidBy == userId || e.AddedBy == userId || e.Shares.Any(s => s.UserId == userId)).Select(e => e.TripId)
            .Union(db.Settlements.Where(s => s.FromUser == userId || s.ToUser == userId || s.RecordedBy == userId).Select(s => s.TripId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var trip in trips)
        {
            // One statement, so that a trip never has the person half replaced.
            var stranger = Ids.New();
            await db.Database.ExecuteSqlAsync($"""
                WITH shares AS (
                    UPDATE expenses.expense_shares s SET user_id = {stranger}
                    FROM expenses.expenses e WHERE e.id = s.expense_id AND e.trip_id = {trip} AND s.user_id = {userId}),
                spent AS (
                    UPDATE expenses.expenses SET
                        paid_by = CASE WHEN paid_by = {userId} THEN {stranger} ELSE paid_by END,
                        added_by = CASE WHEN added_by = {userId} THEN {stranger} ELSE added_by END
                    WHERE trip_id = {trip} AND (paid_by = {userId} OR added_by = {userId}))
                UPDATE expenses.settlements SET
                    from_user = CASE WHEN from_user = {userId} THEN {stranger} ELSE from_user END,
                    to_user = CASE WHEN to_user = {userId} THEN {stranger} ELSE to_user END,
                    recorded_by = CASE WHEN recorded_by = {userId} THEN {stranger} ELSE recorded_by END
                WHERE trip_id = {trip} AND (from_user = {userId} OR to_user = {userId} OR recorded_by = {userId})
                """, cancellationToken).ConfigureAwait(false);
        }
    }
}

internal sealed class ExpensesTripData(ExpensesDbContext db) : ITripDataOwner
{
    public Task DeleteForTripsAsync(IReadOnlyCollection<Guid> tripIds, CancellationToken cancellationToken) =>
        db.Ledgers.Where(l => tripIds.Contains(l.TripId)).ExecuteDeleteAsync(cancellationToken); // Everything else hangs on the ledger.
}
