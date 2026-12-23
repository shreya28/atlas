namespace Atlas.Modules.Expenses.Domain;

/// <summary>Money arithmetic. Amounts are decimals, always whole numbers of the currency's smallest unit; never floating point.</summary>
internal static class Money
{
    /// <summary>Largest amount one expense or payment may have.</summary>
    public const decimal Max = 9_999_999_999m;

    /// <summary>Largest amount after conversion, well inside numeric(19,4).</summary>
    public const decimal MaxInBase = 999_999_999_999m;

    private const int WeightScale = 10_000;

    private static readonly HashSet<string> NoDecimals = ["BIF", "CLP", "DJF", "GNF", "ISK", "JPY", "KMF", "KRW", "PYG", "RWF", "UGX", "VND", "VUV", "XAF", "XOF", "XPF"];
    private static readonly HashSet<string> ThreeDecimals = ["BHD", "IQD", "JOD", "KWD", "LYD", "OMR", "TND"];

    /// <summary>Digits after the decimal point (ISO 4217).</summary>
    public static int Digits(string currency) => NoDecimals.Contains(currency) ? 0 : ThreeDecimals.Contains(currency) ? 3 : 2;

    public static bool Fits(decimal amount, string currency) => decimal.Round(amount, Digits(currency)) == amount;

    public static decimal Convert(decimal amount, decimal rate, string toCurrency) =>
        decimal.Round(amount * rate, Digits(toCurrency), MidpointRounding.AwayFromZero);

    /// <summary>
    /// Divides a total by weight so that the parts always add up to exactly the total. Everyone gets their part rounded
    /// down; the few smallest units left over go to the largest remainders, and on a tie to the payer first.
    /// </summary>
    public static IReadOnlyList<decimal> Allocate(decimal total, string currency, IReadOnlyList<decimal> weights, int payer = -1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(total);
        ArgumentOutOfRangeException.ThrowIfZero(weights.Count);
        var unit = Pow10(Digits(currency));
        var units = (Int128)(total * unit);
        var scaled = weights.Select(w => (Int128)(w * WeightScale)).ToArray();
        var sum = scaled.Aggregate(Int128.Zero, (a, b) => a + b);
        if (sum <= 0 || scaled.Any(w => w < 0))
        {
            throw new ArgumentException("Weights must not be negative, and at least one must be above zero.", nameof(weights));
        }

        var parts = scaled.Select(w => units * w / sum).ToArray();
        var left = (int)(units - parts.Aggregate(Int128.Zero, (a, b) => a + b));
        foreach (var i in Enumerable.Range(0, parts.Length).Where(i => scaled[i] > 0)
            .OrderByDescending(i => units * scaled[i] % sum).ThenByDescending(i => i == payer).ThenBy(i => i).Take(left))
        {
            parts[i]++;
        }

        return [.. parts.Select(p => (decimal)p / unit)];
    }

    private static decimal Pow10(int digits) => digits switch { 0 => 1m, 2 => 100m, _ => 1000m };
}
