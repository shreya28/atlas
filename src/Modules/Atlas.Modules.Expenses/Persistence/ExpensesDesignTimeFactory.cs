using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Expenses.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class ExpensesDesignTimeFactory : IDesignTimeDbContextFactory<ExpensesDbContext>
{
    public ExpensesDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<ExpensesDbContext>();
        builder.UseExpensesPostgres("Host=localhost;Database=atlas_design");
        return new ExpensesDbContext(builder.Options);
    }
}
