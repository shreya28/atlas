using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Atlas.Modules.Expenses.Domain;
using Atlas.Modules.Expenses.Persistence;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Expenses.Rates;

internal sealed record FoundRate(decimal Rate, DateOnly Date);

/// <summary>Looks up stored reference rates. Nothing is requested from outside while a person waits.</summary>
internal sealed class RateBook(ExpensesDbContext db, IClock clock)
{
    /// <summary>The ECB publishes on working days only, so a rate a little older than the expense is normal.</summary>
    public const int MaxAgeDays = 10;

    /// <summary>How much of <paramref name="to"/> one unit of <paramref name="from"/> was worth on or just before the day; null when unknown.</summary>
    public async Task<FoundRate?> FindAsync(string from, string to, DateOnly on, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);
        var day = on < today ? on : today;
        var oldest = day.AddDays(-MaxAgeDays);
        string[] needed = [.. new[] { from, to }.Where(c => c != "EUR").Distinct()];
        var rows = await db.Rates.AsNoTracking().Where(r => needed.Contains(r.Currency) && r.RateDate <= day && r.RateDate >= oldest)
            .ToListAsync(ct).ConfigureAwait(false);
        var newest = rows.GroupBy(r => r.RateDate).Where(g => g.Count() == needed.Length).MaxBy(g => g.Key);
        if (newest is null)
        {
            return null;
        }

        decimal PerEuro(string currency) => currency == "EUR" ? 1m : newest.Single(r => r.Currency == currency).PerEuro;
        var rate = decimal.Round(PerEuro(to) / PerEuro(from), 12);
        return rate > 0 ? new(rate, newest.Key) : null;
    }
}

/// <summary>Reads the ECB's public reference rates (no key, nothing personal sent) and stores the days not stored yet.</summary>
internal sealed class EcbRates(HttpClient http, ExpensesDbContext db, IClock clock)
{
    public static readonly Uri Home = new("https://www.ecb.europa.eu/stats/eurofxref/");

    public async Task<int> UpdateAsync(CancellationToken ct)
    {
        var newest = await db.Rates.MaxAsync(r => (DateOnly?)r.RateDate, ct).ConfigureAwait(false);
        var today = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime);

        // The daily file holds one day. After a gap, and the first time, take the last 90 days.
        var file = newest >= today.AddDays(-1) ? "eurofxref-daily.xml" : "eurofxref-hist-90d.xml";
        var text = await http.GetStringAsync(new Uri(file, UriKind.Relative), ct).ConfigureAwait(false);
        var rates = Parse(text);
        var from = rates.Count == 0 ? today : rates.Min(r => r.RateDate);
        var known = await db.Rates.Where(r => r.RateDate >= from).Select(r => r.RateDate).Distinct().ToListAsync(ct).ConfigureAwait(false);
        db.Rates.AddRange(rates.Where(r => !known.Contains(r.RateDate) && r.RateDate <= today.AddDays(1)));
        return await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    internal static IReadOnlyList<CurrencyRate> Parse(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        XNamespace ns = "http://www.ecb.int/vocabulary/2002-08-01/eurofxref";
        var rates = new List<CurrencyRate>();
        foreach (var day in XDocument.Load(reader).Descendants(ns + "Cube").Where(c => c.Attribute("time") is not null))
        {
            if (!DateOnly.TryParseExact(day.Attribute("time")!.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                throw new FormatException("The rate file has a day that is not a date.");
            }

            foreach (var cube in day.Elements(ns + "Cube"))
            {
                var currency = cube.Attribute("currency")?.Value;
                if (currency is not { Length: 3 } || !decimal.TryParse(cube.Attribute("rate")?.Value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) || rate <= 0)
                {
                    throw new FormatException("The rate file has an entry that is not a rate.");
                }

                rates.Add(new CurrencyRate { Currency = currency, RateDate = date, PerEuro = rate });
            }
        }

        return rates;
    }
}

/// <summary>Keeps the rates current (Expenses:RatesIntervalHours; 0 turns it off, as in tests).</summary>
internal sealed partial class RatesWorker(IServiceScopeFactory scopes, IConfiguration configuration, ILogger<RatesWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hours = configuration.GetValue("Expenses:RatesIntervalHours", 6);
        if (hours <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(hours));
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var added = await scope.ServiceProvider.GetRequiredService<EcbRates>().UpdateAsync(stoppingToken).ConfigureAwait(false);
                if (added > 0)
                {
                    LogUpdated(added);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Old rates stay usable for some days, and people can always type a rate themselves.
                LogFailed(ex);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Stored {Count} new exchange rates")]
    private partial void LogUpdated(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Exchange rates could not be updated; will retry")]
    private partial void LogFailed(Exception ex);
}
