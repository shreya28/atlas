using System.Text.Json;
using Atlas.Modules.Expenses.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Atlas.Modules.Expenses.Persistence;

/// <summary>Owns the <c>expenses</c> schema.</summary>
public sealed class ExpensesDbContext(DbContextOptions<ExpensesDbContext> options) : DbContext(options)
{
    public const string Schema = "expenses";

    public DbSet<TripLedger> Ledgers => Set<TripLedger>();

    public DbSet<Expense> Expenses => Set<Expense>();

    public DbSet<ExpenseShare> Shares => Set<ExpenseShare>();

    public DbSet<Settlement> Settlements => Set<Settlement>();

    public DbSet<CurrencyRate> Rates => Set<CurrencyRate>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<TripLedger>(e =>
        {
            e.ToTable("trip_ledgers", t =>
            {
                t.HasCheckConstraint("ck_trip_ledgers_currency", "currency ~ '^[A-Z]{3}$'");
                t.HasCheckConstraint("ck_trip_ledgers_budget", "budget_total > 0");
            });
            e.HasKey(l => l.TripId);
            e.Property(l => l.TripId).ValueGeneratedNever();
            e.Property(l => l.Currency).HasMaxLength(3);
            e.Property(l => l.BudgetTotal).HasPrecision(19, 4);
            e.Property(l => l.Limits).HasColumnType("jsonb").HasConversion(
                v => JsonSerializer.Serialize(v, JsonSerializerOptions.Default),
                v => JsonSerializer.Deserialize<Dictionary<string, decimal>>(v, JsonSerializerOptions.Default) ?? new(),
                new ValueComparer<Dictionary<string, decimal>>(
                    (a, b) => a!.Count == b!.Count && !a.Except(b).Any(),
                    v => v.Aggregate(0, (h, p) => h ^ HashCode.Combine(p.Key, p.Value)),
                    v => new Dictionary<string, decimal>(v)));
        });

        modelBuilder.Entity<Expense>(e =>
        {
            e.ToTable("expenses", t =>
            {
                t.HasCheckConstraint("ck_expenses_amount", "amount > 0 AND amount_in_base > 0 AND rate > 0");
                t.HasCheckConstraint("ck_expenses_currency", "currency ~ '^[A-Z]{3}$'");
                t.HasCheckConstraint("ck_expenses_category", $"category IN ({string.Join(", ", ExpenseCategories.All.Select(c => $"'{c}'"))})");
            });
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Description).HasMaxLength(Expense.MaxDescription);
            e.Property(x => x.Notes).HasMaxLength(Expense.MaxNotes);
            e.Property(x => x.Category).HasMaxLength(20);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.Amount).HasPrecision(19, 4);
            e.Property(x => x.AmountInBase).HasPrecision(19, 4);
            e.Property(x => x.Rate).HasPrecision(24, 12);
            e.Property(x => x.RateSource).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<TripLedger>().WithMany().HasForeignKey(x => x.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(x => x.Shares).WithOne().HasForeignKey(s => s.ExpenseId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.TripId, x.SpentOn });
            e.HasIndex(x => x.PaidBy);
            e.HasIndex(x => x.AddedBy);
            e.HasIndex(x => new { x.TripId, x.AddedBy, x.RequestKey }).IsUnique().HasFilter("request_key IS NOT NULL").HasDatabaseName("ux_expenses_request_key");
        });

        modelBuilder.Entity<ExpenseShare>(e =>
        {
            e.ToTable("expense_shares", t => t.HasCheckConstraint("ck_expense_shares", "weight > 0 AND amount_in_base >= 0"));
            e.HasKey(s => new { s.ExpenseId, s.UserId });
            e.Property(s => s.Weight).HasPrecision(19, 4);
            e.Property(s => s.AmountInBase).HasPrecision(19, 4);
            e.HasIndex(s => s.UserId);
        });

        modelBuilder.Entity<Settlement>(e =>
        {
            e.ToTable("settlements", t => t.HasCheckConstraint("ck_settlements", "amount > 0 AND from_user <> to_user"));
            e.HasKey(s => s.Id);
            e.Property(s => s.Id).ValueGeneratedNever();
            e.Property(s => s.Amount).HasPrecision(19, 4);
            e.HasOne<TripLedger>().WithMany().HasForeignKey(s => s.TripId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => s.TripId);
            e.HasIndex(s => s.FromUser);
            e.HasIndex(s => s.ToUser);
            e.HasIndex(s => new { s.TripId, s.RecordedBy, s.RequestKey }).IsUnique().HasFilter("request_key IS NOT NULL").HasDatabaseName("ux_settlements_request_key");
        });

        modelBuilder.Entity<CurrencyRate>(e =>
        {
            e.ToTable("currency_rates", t => t.HasCheckConstraint("ck_currency_rates", "per_euro > 0"));
            e.HasKey(r => new { r.RateDate, r.Currency });
            e.Property(r => r.Currency).HasMaxLength(3);
            e.Property(r => r.PerEuro).HasPrecision(24, 12);
        });
    }
}
