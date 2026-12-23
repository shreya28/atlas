using Atlas.Modules.Expenses.Domain;
using Atlas.Modules.Expenses.Persistence;
using Atlas.Modules.Expenses.Rates;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Expenses.Features;

/// <summary>Adds an expense, or edits one when <paramref name="ExpenseId"/> is given.</summary>
internal sealed record SaveExpenseCommand(Guid UserId, Guid TripId, Guid? ExpenseId, SaveExpenseRequest Body, Guid? RequestKey) : IRequest<SavedResponse>;

internal sealed class SaveExpenseValidator : AbstractValidator<SaveExpenseCommand>
{
    public SaveExpenseValidator()
    {
        RuleFor(x => x.Body.Description).Must(d => !string.IsNullOrWhiteSpace(d)).WithMessage("Say what it was for.")
            .MaximumLength(Expense.MaxDescription).WithMessage($"Use up to {Expense.MaxDescription} characters.");
        RuleFor(x => x.Body.Category).Must(c => ExpenseCategories.All.Contains(c)).WithMessage("Choose a category from the list.");
        RuleFor(x => x.Body.Currency).Matches("^[A-Z]{3}$").WithMessage("Use a three-letter currency code, such as INR.");
        RuleFor(x => x.Body.Amount).GreaterThan(0).WithMessage("Enter an amount above zero.").LessThanOrEqualTo(Money.Max).WithMessage("That amount is too large.");
        RuleFor(x => x.Body).Must(b => Money.Fits(b.Amount, b.Currency)).When(x => x.Body.Currency is { Length: 3 })
            .WithMessage(x => $"{x.Body.Currency} has {(Money.Digits(x.Body.Currency) == 0 ? "no decimals" : $"up to {Money.Digits(x.Body.Currency)} decimals")}.").OverridePropertyName("amount");
        RuleFor(x => x.Body.Rate).InclusiveBetween(0.000000000001m, 10_000_000m).When(x => x.Body.Rate is not null).WithMessage("Enter a rate above zero.");
        RuleFor(x => x.Body.Method).IsEnumName(typeof(SplitMethod), caseSensitive: false).WithMessage("Choose how to split it.");
        RuleFor(x => x.Body.Notes).MaximumLength(Expense.MaxNotes).WithMessage($"Use up to {Expense.MaxNotes} characters.");
        RuleFor(x => x.Body.Version).NotNull().When(x => x.ExpenseId is not null).WithMessage("Send the version you read.");
        RuleFor(x => x.Body).Custom((body, context) =>
        {
            if (Split.Problem(body) is { } problem)
            {
                context.AddFailure("shares", problem);
            }
        });
    }
}

internal static class Split
{
    /// <summary>Why the split as typed cannot be used, or null.</summary>
    public static string? Problem(SaveExpenseRequest body)
    {
        if (body.Shares is not { Count: > 0 })
        {
            return "Choose who shares this.";
        }

        if (body.Shares.Count > 50 || body.Shares.Any(s => s is null) || body.Shares.Select(s => s.UserId).Distinct().Count() != body.Shares.Count)
        {
            return "Each person can be in the split once.";
        }

        if (!Enum.TryParse<SplitMethod>(body.Method, ignoreCase: true, out var method) || method == SplitMethod.Equal)
        {
            return null; // Weights don't matter when equal; a wrong method has its own message.
        }

        if (body.Shares.Any(s => s.Weight is not > 0 || s.Weight > Money.Max || decimal.Round(s.Weight.Value, 4) != s.Weight))
        {
            return "Give everyone in the split a number above zero, or take them out of it.";
        }

        var sum = body.Shares.Sum(s => s.Weight!.Value);
        return method switch
        {
            SplitMethod.Exact when body.Currency is { Length: 3 } && body.Shares.Any(s => !Money.Fits(s.Weight!.Value, body.Currency)) => $"The amounts have too many decimals for {body.Currency}.",
            SplitMethod.Exact when sum != body.Amount => "The amounts must add up to the whole expense.",
            SplitMethod.Percent when sum != 100 => "The percentages must add up to 100.",
            SplitMethod.Shares when body.Shares.Any(s => s.Weight > 1000 || s.Weight % 1 != 0) => "Use whole numbers of shares, up to 1000.",
            _ => null,
        };
    }
}

internal sealed class SaveExpenseHandler(ExpensesDbContext db, ITripDirectory trips, LedgerWriter ledgers, RateBook rates, ExpenseNotices notices) : IRequestHandler<SaveExpenseCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(SaveExpenseCommand request, CancellationToken cancellationToken)
    {
        var trip = await trips.FindAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return ExpenseErrors.TripNotFound;
        }

        if (!trip.CanEdit)
        {
            return ExpenseErrors.ViewOnly;
        }

        var body = request.Body;
        if (body.Date < trip.StartDate.AddYears(-2) || body.Date > trip.EndDate.AddYears(1))
        {
            return ExpenseErrors.Invalid("date", "Choose a date from two years before the trip to a year after it.");
        }

        int? alert = null;
        HashSet<Guid> involved = [body.PaidBy, .. body.Shares.Select(s => s.UserId)];
        var repeated = false;
        var saved = await ledgers.ChangeAsync<SavedResponse>(trip, async ledger =>
        {
            Expense? expense = null;
            if (request.ExpenseId is { } id)
            {
                expense = await db.Expenses.Include(e => e.Shares).SingleOrDefaultAsync(e => e.Id == id && e.TripId == trip.Id, cancellationToken).ConfigureAwait(false);
                if (expense is null)
                {
                    return ExpenseErrors.NotFound;
                }

                if (!MayChange(expense, trip, request.UserId))
                {
                    return ExpenseErrors.NotYours;
                }

                if (expense.Version != body.Version)
                {
                    return ExpenseErrors.Changed;
                }
            }
            else
            {
                if (request.RequestKey is { } key && await db.Expenses.Where(e => e.TripId == trip.Id && e.AddedBy == request.UserId && e.RequestKey == key).Select(e => (Guid?)e.Id)
                    .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } earlier)
                {
                    repeated = true;
                    return new SavedResponse(earlier);
                }

                if (await db.Expenses.CountAsync(e => e.TripId == trip.Id, cancellationToken).ConfigureAwait(false) >= Expense.MaxPerTrip)
                {
                    return ExpenseErrors.Full;
                }
            }

            // Someone who left stays on the expenses they were part of, but can't be put on another one.
            var allowed = trip.Members.ToHashSet();
            if (expense is not null)
            {
                allowed.Add(expense.PaidBy);
                allowed.UnionWith(expense.Shares.Select(s => s.UserId));
                involved.Add(expense.PaidBy);
                involved.UnionWith(expense.Shares.Select(s => s.UserId));
            }

            if (!allowed.Contains(body.PaidBy))
            {
                return ExpenseErrors.Invalid("paidBy", "Choose someone who is on this trip.");
            }

            if (body.Shares.Any(s => !allowed.Contains(s.UserId)))
            {
                return ExpenseErrors.Invalid("shares", "Everyone in the split must be on this trip.");
            }

            var (rate, source, rateDate) = await RateAsync(expense, body, ledger.Currency, cancellationToken).ConfigureAwait(false);
            if (rate is null)
            {
                return ExpenseErrors.Invalid("rate", ExpenseErrors.NoRate.Message);
            }

            var inBase = Money.Convert(body.Amount, rate.Value, ledger.Currency);
            if (inBase is <= 0 or > Money.MaxInBase)
            {
                return ExpenseErrors.Invalid("amount", inBase <= 0 ? $"That is less than the smallest amount in {ledger.Currency}." : "That amount is too large.");
            }

            var isNew = expense is null;
            expense ??= new Expense(Ids.New()) { TripId = trip.Id, AddedBy = request.UserId, RequestKey = request.RequestKey, Description = "", Category = "", Currency = "" };
            expense.Description = body.Description.Trim();
            expense.Category = body.Category;
            expense.SpentOn = body.Date;
            expense.Amount = body.Amount;
            expense.Currency = body.Currency;
            expense.Rate = rate.Value;
            expense.RateSource = source;
            expense.RateDate = rateDate;
            expense.AmountInBase = inBase;
            expense.PaidBy = body.PaidBy;
            expense.Method = Enum.Parse<SplitMethod>(body.Method, ignoreCase: true);
            expense.Notes = string.IsNullOrWhiteSpace(body.Notes) ? null : body.Notes.Trim();
            SetShares(expense, body, ledger.Currency);
            if (isNew)
            {
                db.Expenses.Add(expense);
            }
            else
            {
                // Also when only the split changed, so that the version moves on.
                db.Entry(expense).Property(e => e.UpdatedAt).IsModified = true;
            }

            alert = await ledgers.AlertAsync(ledger, cancellationToken).ConfigureAwait(false);
            return new SavedResponse(expense.Id);
        }, cancellationToken).ConfigureAwait(false);

        if (saved.IsSuccess && !repeated)
        {
            var did = request.ExpenseId is null ? "added expenses you share" : "changed an expense you share";
            await notices.SendAsync(trip, request.UserId, involved, request.ExpenseId is null ? "expenses.added" : "expenses.changed", name => $"{name} {did} in “{trip.Title}”.", cancellationToken).ConfigureAwait(false);
            await notices.BudgetAsync(trip, request.UserId, alert, cancellationToken).ConfigureAwait(false);
        }

        return saved;
    }

    internal static bool MayChange(Expense expense, TripFacts trip, Guid userId) =>
        trip.CanEdit && (trip.IsOwner || expense.AddedBy == userId || expense.PaidBy == userId);

    private static void SetShares(Expense expense, SaveExpenseRequest body, string baseCurrency)
    {
        // A fixed order, so that the same split always gives the same shares.
        var people = body.Shares.OrderBy(s => s.UserId).ToList();
        decimal[] weights = [.. people.Select(s => expense.Method == SplitMethod.Equal ? 1m : s.Weight!.Value)];

        var parts = Money.Allocate(expense.AmountInBase, baseCurrency, weights, people.FindIndex(s => s.UserId == expense.PaidBy));
        expense.Shares.RemoveAll(s => people.All(p => p.UserId != s.UserId));
        for (var i = 0; i < people.Count; i++)
        {
            var share = expense.Shares.Find(s => s.UserId == people[i].UserId);
            if (share is null)
            {
                expense.Shares.Add(share = new ExpenseShare { ExpenseId = expense.Id, UserId = people[i].UserId });
            }

            share.Weight = weights[i];
            share.AmountInBase = parts[i];
        }
    }

    private async Task<(decimal? Rate, RateSource Source, DateOnly? Date)> RateAsync(Expense? before, SaveExpenseRequest body, string baseCurrency, CancellationToken ct)
    {
        if (body.Currency == baseCurrency)
        {
            return (1m, RateSource.SameCurrency, null);
        }

        if (body.Rate is { } typed)
        {
            return (decimal.Round(typed, 12), RateSource.Manual, null);
        }

        // An edit that leaves the day and currency alone must not move the amount because a rate was published since.
        if (before is { RateSource: RateSource.Ecb } && before.Currency == body.Currency && before.SpentOn == body.Date)
        {
            return (before.Rate, RateSource.Ecb, before.RateDate);
        }

        var found = await rates.FindAsync(body.Currency, baseCurrency, body.Date, ct).ConfigureAwait(false);
        return (found?.Rate, RateSource.Ecb, found?.Date);
    }
}

internal sealed record DeleteExpenseCommand(Guid UserId, Guid TripId, Guid ExpenseId) : IRequest<Unit>;

internal sealed class DeleteExpenseHandler(ExpensesDbContext db, ITripDirectory trips, LedgerWriter ledgers, ExpenseNotices notices) : IRequestHandler<DeleteExpenseCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteExpenseCommand request, CancellationToken cancellationToken)
    {
        var trip = await trips.FindAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return ExpenseErrors.TripNotFound;
        }

        if (!trip.CanEdit)
        {
            return ExpenseErrors.ViewOnly;
        }

        Guid[] involved = [];
        var result = await ledgers.ChangeAsync<Unit>(trip, async ledger =>
        {
            var expense = await db.Expenses.Include(e => e.Shares).SingleOrDefaultAsync(e => e.Id == request.ExpenseId && e.TripId == trip.Id, cancellationToken).ConfigureAwait(false);
            if (expense is null)
            {
                return Unit.Value; // Already gone.
            }

            if (!SaveExpenseHandler.MayChange(expense, trip, request.UserId))
            {
                return ExpenseErrors.NotYours;
            }

            involved = [expense.PaidBy, .. expense.Shares.Select(s => s.UserId)];
            db.Expenses.Remove(expense);
            await ledgers.AlertAsync(ledger, cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }, cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess)
        {
            await notices.SendAsync(trip, request.UserId, involved, "expenses.deleted", name => $"{name} deleted an expense you shared in “{trip.Title}”.", cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}

// ---- Payments between people ----

internal sealed record AddSettlementCommand(Guid UserId, Guid TripId, SaveSettlementRequest Body, Guid? RequestKey) : IRequest<SavedResponse>;

internal sealed class AddSettlementValidator : AbstractValidator<AddSettlementCommand>
{
    public AddSettlementValidator()
    {
        RuleFor(x => x.Body.Amount).GreaterThan(0).WithMessage("Enter an amount above zero.").LessThanOrEqualTo(Money.MaxInBase).WithMessage("That amount is too large.");
        RuleFor(x => x.Body.To).NotEqual(x => x.Body.From).WithMessage("Choose two different people.");
    }
}

internal sealed class AddSettlementHandler(ExpensesDbContext db, ITripDirectory trips, LedgerWriter ledgers, ExpenseNotices notices, SharedKernel.Time.IClock clock) : IRequestHandler<AddSettlementCommand, SavedResponse>
{
    public async Task<Result<SavedResponse>> Handle(AddSettlementCommand request, CancellationToken cancellationToken)
    {
        var trip = await trips.FindAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return ExpenseErrors.TripNotFound;
        }

        var body = request.Body;
        if (!trip.IsOwner && body.From != request.UserId && body.To != request.UserId)
        {
            return ExpenseErrors.NotYourPayment;
        }

        if (body.Date < trip.StartDate.AddYears(-2) || body.Date > DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(1))
        {
            return ExpenseErrors.Invalid("date", "Choose the day it was paid, up to today.");
        }

        var repeated = false;
        var saved = await ledgers.ChangeAsync<SavedResponse>(trip, async ledger =>
        {
            if (request.RequestKey is { } key && await db.Settlements.Where(s => s.TripId == trip.Id && s.RecordedBy == request.UserId && s.RequestKey == key).Select(s => (Guid?)s.Id)
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false) is { } earlier)
            {
                repeated = true;
                return new SavedResponse(earlier);
            }

            if (!Money.Fits(body.Amount, ledger.Currency))
            {
                return ExpenseErrors.Invalid("amount", $"That has too many decimals for {ledger.Currency}.");
            }

            if (await db.Settlements.CountAsync(s => s.TripId == trip.Id, cancellationToken).ConfigureAwait(false) >= Settlement.MaxPerTrip)
            {
                return ExpenseErrors.Full;
            }

            // Someone who left can still pay what they owe, or be paid.
            foreach (var (id, field) in new[] { (body.From, "from"), (body.To, "to") })
            {
                if (!trip.Members.Contains(id) && !await db.Expenses.AnyAsync(e => e.TripId == trip.Id && (e.PaidBy == id || e.Shares.Any(s => s.UserId == id)), cancellationToken).ConfigureAwait(false))
                {
                    return ExpenseErrors.Invalid(field, "Choose someone who is on this trip.");
                }
            }

            var payment = new Settlement(Ids.New())
            {
                TripId = trip.Id, FromUser = body.From, ToUser = body.To, Amount = body.Amount, PaidOn = body.Date,
                RecordedBy = request.UserId, RequestKey = request.RequestKey, CreatedAt = clock.UtcNow,
            };
            db.Settlements.Add(payment);
            return new SavedResponse(payment.Id);
        }, cancellationToken).ConfigureAwait(false);

        if (saved.IsSuccess && !repeated)
        {
            await notices.SendAsync(trip, request.UserId, [body.From, body.To], "expenses.paid", name => $"{name} recorded a payment with you in “{trip.Title}”.", cancellationToken).ConfigureAwait(false);
        }

        return saved;
    }
}

internal sealed record DeleteSettlementCommand(Guid UserId, Guid TripId, Guid SettlementId) : IRequest<Unit>;

internal sealed class DeleteSettlementHandler(ExpensesDbContext db, ITripDirectory trips, LedgerWriter ledgers, ExpenseNotices notices) : IRequestHandler<DeleteSettlementCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteSettlementCommand request, CancellationToken cancellationToken)
    {
        var trip = await trips.FindAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return ExpenseErrors.TripNotFound;
        }

        Guid[] involved = [];
        var result = await ledgers.ChangeAsync<Unit>(trip, async _ =>
        {
            var payment = await db.Settlements.SingleOrDefaultAsync(s => s.Id == request.SettlementId && s.TripId == trip.Id, cancellationToken).ConfigureAwait(false);
            if (payment is null)
            {
                return Unit.Value;
            }

            if (!trip.IsOwner && payment.FromUser != request.UserId && payment.ToUser != request.UserId)
            {
                return ExpenseErrors.NotYourPayment;
            }

            involved = [payment.FromUser, payment.ToUser];
            db.Settlements.Remove(payment);
            return Unit.Value;
        }, cancellationToken).ConfigureAwait(false);

        if (result.IsSuccess)
        {
            await notices.SendAsync(trip, request.UserId, involved, "expenses.unpaid", name => $"{name} deleted a payment with you in “{trip.Title}”.", cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}

// ---- Budget ----

internal sealed record SaveBudgetCommand(Guid UserId, Guid TripId, SaveBudgetRequest Body) : IRequest<Unit>;

internal sealed class SaveBudgetValidator : AbstractValidator<SaveBudgetCommand>
{
    public SaveBudgetValidator()
    {
        RuleFor(x => x.Body.Total).GreaterThan(0).LessThanOrEqualTo(Money.MaxInBase).When(x => x.Body.Total is not null).WithMessage("Enter an amount above zero, or leave it empty.");
        RuleFor(x => x.Body.Limits).Must(l => l is null || l.All(p => ExpenseCategories.All.Contains(p.Key) && p.Value is > 0 and <= Money.MaxInBase)).WithMessage("Each limit must be above zero.");
        RuleFor(x => x.Body).Must(b => b.Total is null || b.Limits is null || b.Limits.Values.Sum(v => Math.Clamp(v, 0, Money.MaxInBase)) <= b.Total)
            .WithMessage("The limits add up to more than the whole budget.").OverridePropertyName("limits");
    }
}

internal sealed class SaveBudgetHandler(ITripDirectory trips, LedgerWriter ledgers) : IRequestHandler<SaveBudgetCommand, Unit>
{
    public async Task<Result<Unit>> Handle(SaveBudgetCommand request, CancellationToken cancellationToken)
    {
        var trip = await trips.FindAsync(request.TripId, request.UserId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return ExpenseErrors.TripNotFound;
        }

        if (!trip.CanEdit)
        {
            return ExpenseErrors.ViewOnly;
        }

        return await ledgers.ChangeAsync<Unit>(trip, async ledger =>
        {
            if (ledger.BudgetVersion != request.Body.Version)
            {
                return ExpenseErrors.Changed;
            }

            var limits = request.Body.Limits ?? new Dictionary<string, decimal>();
            if (limits.Values.Append(request.Body.Total ?? 0).Any(v => !Money.Fits(v, ledger.Currency)))
            {
                return ExpenseErrors.Invalid("total", $"That has too many decimals for {ledger.Currency}.");
            }

            ledger.BudgetTotal = request.Body.Total;
            ledger.Limits = new Dictionary<string, decimal>(limits);
            ledger.BudgetVersion++;

            // Whoever sets a budget sees at once how much of it is used, so nobody is notified about it.
            await ledgers.AlertAsync(ledger, cancellationToken).ConfigureAwait(false);
            return Unit.Value;
        }, cancellationToken).ConfigureAwait(false);
    }
}
