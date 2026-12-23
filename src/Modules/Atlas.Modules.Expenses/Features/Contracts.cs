namespace Atlas.Modules.Expenses.Features;

public sealed record ShareRequest(Guid UserId, decimal? Weight);

/// <summary>
/// <paramref name="Rate"/>: how much of the trip's currency one unit of <paramref name="Currency"/> cost. Leave it out
/// to use the ECB reference rate of that day. <paramref name="Version"/> is needed when editing.
/// </summary>
public sealed record SaveExpenseRequest(
    string Description, string Category, DateOnly Date, decimal Amount, string Currency, decimal? Rate, Guid PaidBy,
    string Method, IReadOnlyList<ShareRequest> Shares, string? Notes, uint? Version);

public sealed record SaveSettlementRequest(Guid From, Guid To, decimal Amount, DateOnly Date);

public sealed record SaveBudgetRequest(decimal? Total, IReadOnlyDictionary<string, decimal>? Limits, int Version);

public sealed record SavedResponse(Guid Id);

public sealed record LedgerPerson(Guid Id, string Name, bool IsMember, bool IsYou);

public sealed record BudgetResponse(decimal? Total, IReadOnlyDictionary<string, decimal> Limits, int Version);

public sealed record CategoryTotal(string Category, decimal Spent);

public sealed record DayTotal(DateOnly Date, decimal Spent);

public sealed record BalanceResponse(Guid UserId, decimal Paid, decimal Share, decimal Sent, decimal Received, decimal Balance);

public sealed record TransferResponse(Guid From, Guid To, decimal Amount);

public sealed record ShareResponse(Guid UserId, decimal Weight, decimal AmountInBase);

public sealed record ExpenseResponse(
    Guid Id, string Description, string Category, DateOnly Date, decimal Amount, string Currency, decimal Rate, string RateSource, DateOnly? RateDate,
    decimal AmountInBase, Guid PaidBy, Guid AddedBy, string Method, string? Notes, IReadOnlyList<ShareResponse> Shares, bool CanChange, uint Version);

public sealed record SettlementResponse(Guid Id, Guid From, Guid To, decimal Amount, DateOnly Date, Guid RecordedBy, bool CanDelete);

public sealed record LedgerResponse(
    string Currency, int Digits, bool CanAdd, bool IsOwner, BudgetResponse Budget, decimal Spent,
    IReadOnlyList<CategoryTotal> ByCategory, IReadOnlyList<DayTotal> ByDay, IReadOnlyList<LedgerPerson> People,
    IReadOnlyList<BalanceResponse> Balances, IReadOnlyList<TransferResponse> ToSettle,
    IReadOnlyList<ExpenseResponse> Expenses, IReadOnlyList<SettlementResponse> Settlements);

public sealed record LedgerOverview(Guid TripId, string Title, DateOnly StartDate, DateOnly EndDate, string Currency, decimal Spent, decimal? Budget, decimal YourBalance, int Expenses);

/// <summary>Without a reference rate for that currency and day, <paramref name="Rate"/> and <paramref name="Date"/> are null: a normal answer, not a mistake.</summary>
public sealed record RateResponse(string From, string To, decimal? Rate, DateOnly? Date, string Source);
