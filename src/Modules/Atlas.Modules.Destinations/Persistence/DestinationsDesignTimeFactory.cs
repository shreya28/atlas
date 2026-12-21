using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Destinations.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class DestinationsDesignTimeFactory : IDesignTimeDbContextFactory<DestinationsDbContext>
{
    public DestinationsDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<DestinationsDbContext>();
        builder.UseDestinationsPostgres("Host=localhost;Database=atlas_design");
        return new DestinationsDbContext(builder.Options);
    }
}
