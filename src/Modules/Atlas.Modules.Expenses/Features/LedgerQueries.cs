using System.Buffers;
using System.Globalization;
using System.Text;
using Atlas.Modules.Expenses.Domain;
using Atlas.Modules.Expenses.Persistence;
using Atlas.Modules.Expenses.Rates;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Expenses.Features;

internal sealed record GetLedgerQuery(Guid UserId, Guid TripId) : IRequest<LedgerResponse>;

internal sealed class GetLedgerHandler(ExpensesDbContext db, ITripDirectory trips, IPeople people, LedgerWriter ledgers) : IRequestHandler<GetLedgerQuery, LedgerResponse>
{
    public async Task<Result<LedgerResponse>> Handle(GetLedgerQuery request, CancellationToken cancellationToken)
    {
        var trip = await trips.FindAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return ExpenseErrors.TripNotFound;
        }

        var ledger = await db.Ledgers.AsNoTracking().SingleOrDefaultAsync(l => l.TripId == trip.Id, cancellationToken).ConfigureAwait(false);
        var currency = ledger is not null && await ledgers.InUseAsync(ledger, cancellationToken).ConfigureAwait(false) ? ledger.Currency : trip.Currency;
        var expenses = await db.Expenses.AsNoTracking().Include(e => e.Shares).Where(e => e.TripId == trip.Id)
            .OrderByDescending(e => e.SpentOn).ThenByDescending(e => e.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var payments = await db.Settlements.AsNoTracking().Where(s => s.TripId == trip.Id)
            .OrderByDescending(s => s.PaidOn).ThenByDescending(s => s.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var balances = Balances.Of(expenses, payments);

        return new LedgerResponse(
            currency, Money.Digits(currency), trip.CanEdit, trip.IsOwner,
            new(ledger?.BudgetTotal, ledger?.Limits ?? [], ledger?.BudgetVersion ?? 0),
            expenses.Sum(e => e.AmountInBase),
            [.. expenses.GroupBy(e => e.Category).Select(g => new CategoryTotal(g.Key, g.Sum(e => e.AmountInBase))).OrderByDescending(c => c.Spent).ThenBy(c => c.Category, StringComparer.Ordinal)],
            [.. expenses.GroupBy(e => e.SpentOn).Select(g => new DayTotal(g.Key, g.Sum(e => e.AmountInBase))).OrderBy(d => d.Date)],
            await PeopleAsync(people, trip, request.UserId, balances, expenses, cancellationToken).ConfigureAwait(false),
            [.. balances.Select(b => new BalanceResponse(b.UserId, b.Paid, b.Share, b.Sent, b.Received, b.Balance))],
            [.. Balances.Settle(balances).Select(t => new TransferResponse(t.From, t.To, t.Amount))],
            [.. expenses.Select(e => new ExpenseResponse(
                e.Id, e.Description, e.Category, e.SpentOn, e.Amount, e.Currency, e.Rate, e.RateSource.ToString(), e.RateDate, e.AmountInBase,
                e.PaidBy, e.AddedBy, e.Method.ToString(), e.Notes,
                [.. e.Shares.OrderBy(s => s.UserId).Select(s => new ShareResponse(s.UserId, s.Weight, s.AmountInBase))],
                SaveExpenseHandler.MayChange(e, trip, request.UserId), e.Version))],
            [.. payments.Select(s => new SettlementResponse(s.Id, s.FromUser, s.ToUser, s.Amount, s.PaidOn, s.RecordedBy,
                trip.IsOwner || s.FromUser == request.UserId || s.ToUser == request.UserId))]);
    }

    /// <summary>Everyone on the trip, and everyone who is still in its expenses. A deleted account has no name any more.</summary>
    internal static async Task<IReadOnlyList<LedgerPerson>> PeopleAsync(IPeople people, TripFacts trip, Guid userId, IReadOnlyList<PersonBalance> balances, IEnumerable<Expense> expenses, CancellationToken ct)
    {
        Guid[] ids = [.. trip.Members.Concat(balances.Select(b => b.UserId)).Concat(expenses.Select(e => e.AddedBy)).Distinct()];
        var names = await people.NamesAsync(ids, ct).ConfigureAwait(false);
        var unnamed = ids.Where(id => !names.ContainsKey(id)).Order().ToList();
        return [.. ids.Select(id => new LedgerPerson(
                id,
                names.GetValueOrDefault(id) ?? (unnamed.Count == 1 ? "Former member" : $"Former member {unnamed.IndexOf(id) + 1}"),
                trip.Members.Contains(id), id == userId))
            .OrderByDescending(p => p.IsYou).ThenByDescending(p => p.IsMember).ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id)];
    }
}

internal sealed record ListLedgersQuery(Guid UserId) : IRequest<IReadOnlyList<LedgerOverview>>;

internal sealed class ListLedgersHandler(ExpensesDbContext db, ITripDirectory trips) : IRequestHandler<ListLedgersQuery, IReadOnlyList<LedgerOverview>>
{
    public async Task<Result<IReadOnlyList<LedgerOverview>>> Handle(ListLedgersQuery request, CancellationToken cancellationToken)
    {
        var mine = await trips.ListAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        Guid[] ids = [.. mine.Select(t => t.Id)];
        var me = request.UserId;
        var ledgers = await db.Ledgers.AsNoTracking().Where(l => ids.Contains(l.TripId)).ToDictionaryAsync(l => l.TripId, cancellationToken).ConfigureAwait(false);
        var totals = await db.Expenses.Where(e => ids.Contains(e.TripId)).GroupBy(e => e.TripId)
            .Select(g => new { TripId = g.Key, Count = g.Count(), Spent = g.Sum(e => e.AmountInBase), Paid = g.Sum(e => e.PaidBy == me ? e.AmountInBase : 0m) })
            .ToDictionaryAsync(t => t.TripId, cancellationToken).ConfigureAwait(false);
        var shares = await (from s in db.Shares join e in db.Expenses on s.ExpenseId equals e.Id where s.UserId == me && ids.Contains(e.TripId) group s by e.TripId into g select new { g.Key, Sum = g.Sum(s => s.AmountInBase) })
            .ToDictionaryAsync(s => s.Key, s => s.Sum, cancellationToken).ConfigureAwait(false);
        var payments = await db.Settlements.Where(s => ids.Contains(s.TripId) && (s.FromUser == me || s.ToUser == me)).GroupBy(s => s.TripId)
            .Select(g => new { g.Key, Net = g.Sum(s => s.FromUser == me ? s.Amount : -s.Amount) })
            .ToDictionaryAsync(s => s.Key, s => s.Net, cancellationToken).ConfigureAwait(false);

        return mine.OrderByDescending(t => t.StartDate).ThenBy(t => t.Id).Select(t =>
        {
            var total = totals.GetValueOrDefault(t.Id);
            var ledger = ledgers.GetValueOrDefault(t.Id);
            var used = total is not null || ledger?.BudgetTotal is not null || ledger?.Limits.Count > 0 || payments.ContainsKey(t.Id);
            return new LedgerOverview(t.Id, t.Title, t.StartDate, t.EndDate, used ? ledger!.Currency : t.Currency, total?.Spent ?? 0, ledger?.BudgetTotal,
                (total?.Paid ?? 0) - shares.GetValueOrDefault(t.Id) + payments.GetValueOrDefault(t.Id), total?.Count ?? 0);
        }).ToList();
    }
}

internal sealed record GetRateQuery(string From, string To, DateOnly On) : IRequest<RateResponse>;

internal sealed class GetRateHandler(RateBook rates) : IRequestHandler<GetRateQuery, RateResponse>
{
    public async Task<Result<RateResponse>> Handle(GetRateQuery request, CancellationToken cancellationToken)
    {
        // The euro's first reference rates are from 4 January 1999.
        var found = request.From is { Length: 3 } && request.To is { Length: 3 } && request.On >= new DateOnly(1999, 1, 4)
            ? await rates.FindAsync(request.From, request.To, request.On, cancellationToken).ConfigureAwait(false)
            : null;
        return new RateResponse(request.From, request.To, found?.Rate, found?.Date, "European Central Bank");
    }
}

// ---- Spreadsheet export ----

internal sealed record ExportLedgerQuery(Guid UserId, Guid TripId) : IRequest<byte[]>;

internal sealed class ExportLedgerHandler(ISender sender) : IRequestHandler<ExportLedgerQuery, byte[]>
{
    public async Task<Result<byte[]>> Handle(ExportLedgerQuery request, CancellationToken cancellationToken)
    {
        var ledger = await sender.Send(new GetLedgerQuery(request.UserId, request.TripId), cancellationToken).ConfigureAwait(false);
        return ledger.IsSuccess ? LedgerCsv.Write(ledger.Value) : ledger.Error;
    }
}

internal static class LedgerCsv
{
    private static readonly SearchValues<char> NeedQuotes = SearchValues.Create(",\"\r\n\t'");

    public static byte[] Write(LedgerResponse ledger)
    {
        var names = ledger.People.ToDictionary(p => p.Id, p => p.Name);
        var inSplits = ledger.People.Where(p => ledger.Expenses.Any(e => e.Shares.Any(s => s.UserId == p.Id))).ToList();
        var text = new StringBuilder();
        void Row(IEnumerable<string> cells) => text.AppendJoin(',', cells).Append("\r\n");
        string Base(decimal amount) => amount.ToString($"F{ledger.Digits}", CultureInfo.InvariantCulture);

        Row([.. new[] { "Type", "Date", "Description", "Category", "Paid by", "Paid to", "Amount", "Currency", "Rate", $"Amount in {ledger.Currency}" }.Select(Text), .. inSplits.Select(p => Text($"Share: {p.Name}")), "Notes"]);
        foreach (var e in ledger.Expenses.Reverse())
        {
            Row([
                "Expense", Date(e.Date), Text(e.Description), e.Category, Text(names[e.PaidBy]), "",
                e.Amount.ToString($"F{Money.Digits(e.Currency)}", CultureInfo.InvariantCulture), e.Currency, e.Rate.ToString("0.############", CultureInfo.InvariantCulture), Base(e.AmountInBase),
                .. inSplits.Select(p => e.Shares.FirstOrDefault(s => s.UserId == p.Id) is { } share ? Base(share.AmountInBase) : ""), Text(e.Notes ?? "")]);
        }

        foreach (var s in ledger.Settlements.Reverse())
        {
            Row(["Payment", Date(s.Date), "", "", Text(names[s.From]), Text(names[s.To]), Base(s.Amount), ledger.Currency, "1", Base(s.Amount), .. inSplits.Select(_ => ""), ""]);
        }

        // The mark at the start makes Excel read names such as தமிழ் correctly.
        return [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Text typed by people. Spreadsheets run a cell that starts like a formula, so such a cell gets a quote in front.</summary>
    internal static string Text(string value)
    {
        var first = value.AsSpan().TrimStart();
        var safe = first.Length > 0 && first[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠' ? "'" + value : value;
        return safe.AsSpan().ContainsAny(NeedQuotes) ? $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : safe;
    }
}
