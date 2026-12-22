using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Trips.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class TripsDesignTimeFactory : IDesignTimeDbContextFactory<TripsDbContext>
{
    public TripsDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<TripsDbContext>();
        builder.UseTripsPostgres("Host=localhost;Database=atlas_design");
        return new TripsDbContext(builder.Options);
    }
}
