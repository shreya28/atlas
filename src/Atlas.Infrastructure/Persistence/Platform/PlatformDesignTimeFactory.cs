using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Infrastructure.Persistence.Platform;

/// <summary>Used only by `dotnet ef` to generate migrations; never at runtime. No real credentials here.</summary>
internal sealed class PlatformDesignTimeFactory : IDesignTimeDbContextFactory<PlatformDbContext>
{
    public PlatformDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<PlatformDbContext>();
        // Design-time only (dotnet ef): EF never opens this connection when generating migrations.
        builder.UseAtlasPostgres("Host=localhost;Database=atlas_design", PlatformDbContext.Schema);
        return new PlatformDbContext(builder.Options);
    }
}
