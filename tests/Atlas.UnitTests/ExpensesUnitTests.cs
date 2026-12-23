using System.Globalization;
using System.Text;
using Atlas.Modules.Expenses.Domain;
using Atlas.Modules.Expenses.Features;
using Atlas.Modules.Expenses.Rates;
using FsCheck;
using FsCheck.Fluent;

namespace Atlas.UnitTests;

/// <summary>Money rules (M8). The properties run on hundreds of random ledgers; a failure prints the case that broke it.</summary>
public class ExpensesUnitTests
{
    private static readonly string[] Currencies = ["INR", "JPY", "KWD"];
    private static readonly Config Many = Config.QuickThrowOnFailure.WithMaxTest(500);

    private static Guid P(int n) => new($"00000000-0000-0000-0000-{n:D12}");

    private static decimal Unit(string currency) => Money.Digits(currency) switch { 0 => 1m, 2 => 0.01m, _ => 0.001m };

    private static Expense Paid(Guid by, decimal amount, params (Guid Who, decimal Share)[] shares)
    {
        var expense = new Expense(Guid.NewGuid()) { Description = "x", Category = "food", Currency = "INR", PaidBy = by, AmountInBase = amount };
        expense.Shares.AddRange(shares.Select(s => new ExpenseShare { ExpenseId = expense.Id, UserId = s.Who, Weight = 1, AmountInBase = s.Share }));
        return expense;
    }

    /// <summary>Random expenses and payments between up to 12 people.</summary>
    private static Gen<(List<Expense> Expenses, List<Settlement> Payments)> Ledgers()
    {
        var expense =
            from units in Gen.Choose(1, 50_000_000)
            from payer in Gen.Choose(0, 11)
            from sharers in Gen.SubListOf(Enumerable.Range(0, 12)).Where(s => s.Count > 0)
            from weights in Gen.ArrayOf(Gen.Choose(1, 9999), sharers.Count)
            select Make(units, payer, [.. sharers], weights);
        var payment =
            from units in Gen.Choose(1, 5_000_000)
            from a in Gen.Choose(0, 11)
            from step in Gen.Choose(1, 11)
            select new Settlement(Guid.NewGuid()) { FromUser = P(a), ToUser = P((a + step) % 12), Amount = units / 100m };
        return from e in Gen.ListOf(expense) from s in Gen.ListOf(payment) select (e.ToList(), s.ToList());

        static Expense Make(int units, int payer, int[] sharers, int[] weights)
        {
            var total = units / 100m;
            var parts = Money.Allocate(total, "INR", [.. weights.Select(w => (decimal)w)], Array.IndexOf(sharers, payer));
            return Paid(P(payer), total, [.. sharers.Select((s, i) => (P(s), parts[i]))]);
        }
    }

    [Fact]
    public void Parts_always_add_up_to_the_total_and_are_fair_to_the_smallest_unit()
    {
        var cases =
            from currency in Gen.Elements(Currencies)
            from units in Gen.Choose(0, int.MaxValue)
            from weights in Gen.NonEmptyListOf(Gen.Choose(1, 1_000_000))
            from payer in Gen.Choose(-1, 5)
            select (currency, units, weights: weights.Select(w => w / 100m).ToList(), payer);
        Prop.ForAll(cases.ToArbitrary(), c =>
        {
            var unit = Unit(c.currency);
            var total = c.units * unit;
            var parts = Money.Allocate(total, c.currency, c.weights, c.payer);
            var sum = c.weights.Sum();
            return parts.Sum() == total
                && parts.All(p => p >= 0 && Money.Fits(p, c.currency))
                && parts.Select((p, i) => Math.Abs(p - (total * c.weights[i] / sum))).All(off => off < unit * 1.000001m);
        }).Check(Many);
    }

    [Fact]
    public void Balances_always_add_up_to_zero_and_the_suggested_payments_settle_everyone()
    {
        Prop.ForAll(Ledgers().ToArbitrary(), l =>
        {
            var balances = Balances.Of(l.Expenses, l.Payments);
            var transfers = Balances.Settle(balances);
            var after = Balances.Of(l.Expenses, [.. l.Payments, .. transfers.Select(t => new Settlement(Guid.NewGuid()) { FromUser = t.From, ToUser = t.To, Amount = t.Amount })]);
            var open = balances.Count(b => b.Balance != 0);
            return balances.Sum(b => b.Balance) == 0
                && after.All(b => b.Balance == 0)
                && transfers.All(t => t.Amount > 0 && t.From != t.To && Money.Fits(t.Amount, "INR"))
                && transfers.Count <= Math.Max(0, open - 1);
        }).Check(Many);
    }

    [Fact]
    public void The_number_of_payments_is_the_smallest_possible()
    {
        // Compared with trying every way of splitting people into groups that cancel out.
        var cases = Gen.ListOf(Gen.Choose(-4, 4).Where(n => n != 0)).Where(l => l.Count is > 0 and < 8);
        Prop.ForAll(cases.ToArbitrary(), amounts =>
        {
            int[] all = amounts.Sum() == 0 ? [.. amounts] : [.. amounts, -amounts.Sum()];
            var balances = all.Select((a, i) => new PersonBalance(P(i), Math.Max(a, 0), Math.Max(-a, 0), 0, 0));
            return Balances.Settle(balances).Count == all.Length - MostGroups([.. all]);
        }).Check(Many);

        static int MostGroups(List<int> left)
        {
            if (left.Count == 0)
            {
                return 0;
            }

            var best = 0;
            for (var set = 0; set < 1 << (left.Count - 1); set++)
            {
                var inGroup = Enumerable.Range(1, left.Count - 1).Where(i => (set & (1 << (i - 1))) != 0).Prepend(0).ToHashSet();
                if (inGroup.Sum(i => left[i]) == 0)
                {
                    best = Math.Max(best, 1 + MostGroups([.. left.Where((_, i) => !inGroup.Contains(i))]));
                }
            }

            return best;
        }
    }

    [Fact]
    public void A_large_group_is_still_settled()
    {
        var balances = Enumerable.Range(0, 40).Select(i => new PersonBalance(P(i), i < 20 ? 7.31m : 0, i < 20 ? 0 : 7.31m, 0, 0)).ToList();
        var left = balances.ToDictionary(b => b.UserId, b => b.Balance);
        foreach (var t in Balances.Settle(balances))
        {
            left[t.From] += t.Amount;
            left[t.To] -= t.Amount;
        }

        left.Values.Should().OnlyContain(v => v == 0);
    }

    [Theory]
    [InlineData("INR", "100", "33.33,33.34,33.33", 1)]
    [InlineData("INR", "100", "33.34,33.33,33.33", -1)]
    [InlineData("INR", "0.02", "0,0.01,0.01", 2)]
    [InlineData("JPY", "1000", "333,333,334", 2)]
    [InlineData("KWD", "1", "0.334,0.333,0.333", 0)]
    public void The_odd_unit_goes_to_the_payer(string currency, string total, string expected, int payer)
    {
        var parts = Money.Allocate(decimal.Parse(total, CultureInfo.InvariantCulture), currency, [1, 1, 1], payer);
        if (total == "0.02")
        {
            parts[payer].Should().Be(0.01m);
            parts.Sum().Should().Be(0.02m);
            return;
        }

        parts.Should().Equal(expected.Split(',').Select(p => decimal.Parse(p, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void The_largest_amounts_do_not_overflow()
    {
        var parts = Money.Allocate(Money.MaxInBase, "KWD", [Money.Max, Money.Max, 0.0001m]);
        parts.Sum().Should().Be(Money.MaxInBase);
        Money.Convert(Money.Max, 10_000_000m, "INR").Should().BePositive();
    }

    private static SaveExpenseRequest Body(string method, decimal amount, params decimal?[] weights) => new(
        "Dinner", "food", new DateOnly(2027, 1, 15), amount, "INR", null, P(0), method, [.. weights.Select((w, i) => new ShareRequest(P(i), w))], null, null);

    [Theory]
    [InlineData("equal", true, null, null)]
    [InlineData("exact", true, 60.5, 39.5)]
    [InlineData("exact", false, 60.0, 39.5)]
    [InlineData("exact", false, 60.555, 39.445)]
    [InlineData("exact", false, 100.0, 0.0)]
    [InlineData("percent", true, 33.33, 66.67)]
    [InlineData("percent", false, 33.33, 66.66)]
    [InlineData("percent", false, 150.0, -50.0)]
    [InlineData("shares", true, 1.0, 2.0)]
    [InlineData("shares", false, 1.5, 2.0)]
    [InlineData("shares", false, 1.0, null)]
    public void A_split_must_make_sense(string method, bool ok, double? a, double? b) =>
        (Split.Problem(Body(method, 100, (decimal?)a, (decimal?)b)) is null).Should().Be(ok);

    [Fact]
    public void A_split_needs_different_people() =>
        Split.Problem(Body("equal", 100) with { Shares = [new(P(1), null), new(P(1), null)] }).Should().NotBeNull();

    [Theory]
    [InlineData(79.99, 100.0, 0)]
    [InlineData(80.0, 100.0, 80)]
    [InlineData(99.99, 100.0, 80)]
    [InlineData(100.0, 100.0, 100)]
    [InlineData(500.0, null, 0)]
    public void Budget_alerts_come_at_80_and_100_percent(double spent, double? budget, int level) =>
        TripLedger.AlertLevel((decimal)spent, (decimal?)budget).Should().Be(level);

    [Theory]
    [InlineData("Dinner", "Dinner")]
    [InlineData("Dinner, drinks", "\"Dinner, drinks\"")]
    [InlineData("The \"Spice\" farm", "\"The \"\"Spice\"\" farm\"")]
    [InlineData("=HYPERLINK(\"http://x\")", "\"'=HYPERLINK(\"\"http://x\"\")\"")]
    [InlineData("  =1+1", "\"'  =1+1\"")]
    [InlineData("-2+3", "\"'-2+3\"")]
    [InlineData("@SUM(A1)", "\"'@SUM(A1)\"")]
    [InlineData("சாப்பாடு", "சாப்பாடு")]
    public void Typed_text_is_never_a_formula_in_the_spreadsheet(string typed, string cell) => LedgerCsv.Text(typed).Should().Be(cell);

    [Fact]
    public void The_spreadsheet_starts_with_a_mark_so_that_excel_reads_every_script() =>
        LedgerCsv.Write(new("INR", 2, true, true, new(null, new Dictionary<string, decimal>(), 0), 0, [], [], [], [], [], [], [])).Take(3).Should().Equal(Encoding.UTF8.GetPreamble());

    private const string Feed = """
        <?xml version="1.0" encoding="UTF-8"?>
        <gesmes:Envelope xmlns:gesmes="http://www.gesmes.org/xml/2002-08-01" xmlns="http://www.ecb.int/vocabulary/2002-08-01/eurofxref">
          <gesmes:subject>Reference rates</gesmes:subject>
          <Cube><Cube time="2026-12-22"><Cube currency="USD" rate="1.0690"/><Cube currency="JPY" rate="172.84"/></Cube>
          <Cube time="2026-12-21"><Cube currency="USD" rate="1.0701"/></Cube></Cube>
        </gesmes:Envelope>
        """;

    [Fact]
    public void The_rate_file_is_read() =>
        EcbRates.Parse(Feed).Select(r => (r.Currency, r.RateDate.Day, r.PerEuro)).Should().Equal(("USD", 22, 1.0690m), ("JPY", 22, 172.84m), ("USD", 21, 1.0701m));

    [Theory]
    [InlineData("1.0690", "0")]
    [InlineData("1.0690", "-1")]
    [InlineData("1.0690", "1,069")]
    [InlineData("2026-12-22", "yesterday")]
    [InlineData("\"USD\"", "\"DOLLAR\"")]
    public void A_damaged_rate_file_is_refused(string good, string bad) =>
        FluentActions.Invoking(() => EcbRates.Parse(Feed.Replace(good, bad, StringComparison.Ordinal))).Should().Throw<FormatException>();

    [Fact]
    public void A_rate_file_cannot_bring_its_own_entities() =>
        FluentActions.Invoking(() => EcbRates.Parse(Feed.Replace("<gesmes:Envelope", "<!DOCTYPE x [<!ENTITY a \"b\">]><gesmes:Envelope", StringComparison.Ordinal))).Should().Throw<System.Xml.XmlException>();
}
