using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Expenses.Domain;

/// <summary>A trip's money: one currency for all its totals, and the budget. Follows the trip's currency until it is first used.</summary>
public sealed class TripLedger
{
    public Guid TripId { get; init; }

    public required string Currency { get; set; }

    public decimal? BudgetTotal { get; set; }

    /// <summary>Optional limits by category.</summary>
    public Dictionary<string, decimal> Limits { get; set; } = [];

    /// <summary>Goes up with every budget edit, so that an edit based on an old one is refused.</summary>
    public int BudgetVersion { get; set; }

    /// <summary>The share of the budget (0, 80 or 100 percent) people were last told about.</summary>
    public int AlertedPercent { get; set; }

    public static int AlertLevel(decimal spent, decimal? budget) =>
        budget is not > 0 ? 0 : spent >= budget ? 100 : spent >= budget * 0.8m ? 80 : 0;
}

public static class ExpenseCategories
{
    public static readonly string[] All = ["stay", "transport", "food", "activities", "shopping", "fees", "other"];
}

public enum SplitMethod
{
    Equal,
    Exact,
    Percent,
    Shares,
}

/// <summary>Where the exchange rate came from.</summary>
public enum RateSource
{
    SameCurrency,
    Ecb,
    Manual,
}

public sealed class Expense(Guid id) : Entity<Guid>(id), IAuditable
{
    public const int MaxPerTrip = 1000;
    public const int MaxDescription = 120;
    public const int MaxNotes = 500;

    public Guid TripId { get; init; }

    public Guid PaidBy { get; set; }

    public Guid AddedBy { get; init; }

    public required string Description { get; set; }

    public required string Category { get; set; }

    public DateOnly SpentOn { get; set; }

    /// <summary>What was paid, in <see cref="Currency"/>.</summary>
    public decimal Amount { get; set; }

    public required string Currency { get; set; }

    /// <summary>How much of the ledger's currency one unit of <see cref="Currency"/> is worth. Fixed when the expense is saved.</summary>
    public decimal Rate { get; set; }

    public RateSource RateSource { get; set; }

    /// <summary>The day the reference rate is from; it can be earlier than the expense, as there are none at weekends.</summary>
    public DateOnly? RateDate { get; set; }

    /// <summary>The amount in the ledger's currency. The shares add up to exactly this.</summary>
    public decimal AmountInBase { get; set; }

    public SplitMethod Method { get; set; }

    public string? Notes { get; set; }

    /// <summary>The client's Idempotency-Key, so that a repeated request does not add the expense twice.</summary>
    public Guid? RequestKey { get; init; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public uint Version { get; init; }

    public List<ExpenseShare> Shares { get; } = [];
}

public sealed class ExpenseShare
{
    public Guid ExpenseId { get; init; }

    public Guid UserId { get; init; }

    /// <summary>What was typed: an amount, a percentage or a number of shares, depending on the method (1 when equal).</summary>
    public decimal Weight { get; set; }

    public decimal AmountInBase { get; set; }
}

/// <summary>A payment one person made to another, outside Atlas, in the ledger's currency.</summary>
public sealed class Settlement(Guid id) : Entity<Guid>(id)
{
    public const int MaxPerTrip = 1000;

    public Guid TripId { get; init; }

    public Guid FromUser { get; init; }

    public Guid ToUser { get; init; }

    public decimal Amount { get; init; }

    public DateOnly PaidOn { get; init; }

    public Guid RecordedBy { get; init; }

    public Guid? RequestKey { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

/// <summary>A European Central Bank reference rate: how much of a currency one euro was worth that day.</summary>
public sealed class CurrencyRate
{
    public required string Currency { get; init; }

    public DateOnly RateDate { get; init; }

    public decimal PerEuro { get; init; }
}
