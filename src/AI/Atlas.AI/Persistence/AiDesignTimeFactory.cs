using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.AI.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class AiDesignTimeFactory : IDesignTimeDbContextFactory<AiDbContext>
{
    public AiDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<AiDbContext>();
        builder.UseAiPostgres("Host=localhost;Database=atlas_design");
        return new AiDbContext(builder.Options);
    }
}
