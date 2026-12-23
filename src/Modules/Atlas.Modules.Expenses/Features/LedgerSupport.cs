using Atlas.Infrastructure.Http;
using Atlas.Modules.Expenses.Domain;
using Atlas.Modules.Expenses.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Expenses.Features;

internal static class ExpenseErrors
{
    // The same answer as everywhere else for a trip that is not yours, so ids can't be probed.
    public static readonly Error TripNotFound = Error.NotFound("trips.not_found", "We couldn’t find that trip.");

    public static readonly Error NotFound = Error.NotFound("expenses.not_found", "That is no longer on this trip.");

    public static readonly Error ViewOnly = new("expenses.view_only", "You can see this trip’s expenses but not change them. Ask the trip’s owner if you need to.", ErrorKind.Forbidden);

    public static readonly Error NotYours = new("expenses.not_yours", "Only the person who added or paid this, or the trip’s owner, can change it.", ErrorKind.Forbidden);

    public static readonly Error NotYourPayment = new("expenses.not_your_payment", "Only the two people in a payment, or the trip’s owner, can record or delete it.", ErrorKind.Forbidden);

    public static readonly Error Changed = Error.Conflict("expenses.changed", "This was changed somewhere else. Close this window to see the latest version, then try again.");

    public static readonly Error Full = Error.Conflict("expenses.full", $"A trip can hold up to {Expense.MaxPerTrip} expenses and {Settlement.MaxPerTrip} payments.");

    public static readonly Error NoRate = Error.NotFound("expenses.no_rate", "There is no reference rate for that currency and day. Type the rate you paid.");

    public static Error Invalid(string field, string message) =>
        Error.Validation(new Dictionary<string, string[]> { [field] = [message] });
}

/// <summary>
/// Runs every change to a trip's money one at a time: the ledger row is locked first, so limits, the ledger's
/// currency and budget alerts are always worked out from the latest numbers.
/// </summary>
internal sealed class LedgerWriter(ExpensesDbContext db)
{
    public Task<Result<T>> ChangeAsync<T>(TripFacts trip, Func<TripLedger, Task<Result<T>>> change, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            await db.Database.ExecuteSqlAsync($$"""
                INSERT INTO expenses.trip_ledgers (trip_id, currency, limits, budget_version, alerted_percent)
                VALUES ({{trip.Id}}, {{trip.Currency}}, '{}'::jsonb, 0, 0) ON CONFLICT (trip_id) DO NOTHING
                """, ct).ConfigureAwait(false);
            var ledger = await db.Ledgers.FromSql($"SELECT * FROM expenses.trip_ledgers WHERE trip_id = {trip.Id} FOR UPDATE").SingleAsync(ct).ConfigureAwait(false);
            if (ledger.Currency != trip.Currency && !await InUseAsync(ledger, ct).ConfigureAwait(false))
            {
                ledger.Currency = trip.Currency;
            }

            var result = await change(ledger).ConfigureAwait(false);
            if (!result.IsSuccess)
            {
                return result;
            }

            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return result;
        });

    /// <summary>Once there is an amount in it, a ledger keeps its currency, even if the trip's own currency changes.</summary>
    public async Task<bool> InUseAsync(TripLedger ledger, CancellationToken ct) =>
        ledger.BudgetTotal is not null || ledger.Limits.Count > 0
        || await db.Expenses.AnyAsync(e => e.TripId == ledger.TripId, ct).ConfigureAwait(false)
        || await db.Settlements.AnyAsync(s => s.TripId == ledger.TripId, ct).ConfigureAwait(false);

    /// <summary>Saves, then works out the budget level. Returns 80 or 100 when people should be told, otherwise null.</summary>
    public async Task<int?> AlertAsync(TripLedger ledger, CancellationToken ct)
    {
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
        var spent = await db.Expenses.Where(e => e.TripId == ledger.TripId).SumAsync(e => e.AmountInBase, ct).ConfigureAwait(false);
        var level = TripLedger.AlertLevel(spent, ledger.BudgetTotal);
        int? tell = level > ledger.AlertedPercent ? level : null;
        ledger.AlertedPercent = level;
        return tell;
    }
}

/// <summary>Notices about money name the trip and the person, never an amount.</summary>
internal sealed class ExpenseNotices(IPeople people, INotifier notifier)
{
    public async Task SendAsync(TripFacts trip, Guid actorId, IEnumerable<Guid> to, string kind, Func<string, string> text, CancellationToken ct)
    {
        Guid[] others = [.. to.Distinct().Where(id => id != actorId && trip.Members.Contains(id))];
        if (others.Length == 0)
        {
            return;
        }

        var name = (await people.NamesAsync([actorId], ct).ConfigureAwait(false)).GetValueOrDefault(actorId) ?? "Someone";
        await notifier.NotifyAsync(others, new(kind, text(name), $"/trips/{trip.Id}?tab=expenses", actorId, $"trip:{trip.Id}:{kind}"), ct).ConfigureAwait(false);
    }

    public Task BudgetAsync(TripFacts trip, Guid actorId, int? percent, CancellationToken ct) => percent is null
        ? Task.CompletedTask
        : notifier.NotifyAsync(trip.Members, new("expenses.budget", percent >= 100 ? $"“{trip.Title}” has used its whole budget." : $"“{trip.Title}” has used {percent}% of its budget.", $"/trips/{trip.Id}?tab=expenses", actorId, $"trip:{trip.Id}:budget"), ct);
}

/// <summary>After a successful change, tells the members' open tabs that this trip's expenses changed.</summary>
internal sealed class LedgerChangeFilter(ILiveUpdates live) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        var result = await next(context).ConfigureAwait(false);
        if (!HttpMethods.IsGet(http.Request.Method) && result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 } && Guid.TryParse(http.GetRouteValue("id") as string, out var tripId))
        {
            var members = await http.RequestServices.GetRequiredService<ITripAudience>().MembersAsync(tripId, http.RequestAborted).ConfigureAwait(false);
            if (members.Contains(http.User.GetUserId()))
            {
                await live.SendAsync(members, "tripChanged", new { tripId, area = "expenses" }).ConfigureAwait(false);
            }
        }

        return result;
    }
}
