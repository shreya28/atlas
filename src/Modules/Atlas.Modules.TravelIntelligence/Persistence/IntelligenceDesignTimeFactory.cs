using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.TravelIntelligence.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class IntelligenceDesignTimeFactory : IDesignTimeDbContextFactory<IntelligenceDbContext>
{
    public IntelligenceDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<IntelligenceDbContext>();
        builder.UseIntelligencePostgres("Host=localhost;Database=atlas_design");
        return new IntelligenceDbContext(builder.Options);
    }
}
