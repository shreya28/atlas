using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Community.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class CommunityDesignTimeFactory : IDesignTimeDbContextFactory<CommunityDbContext>
{
    public CommunityDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<CommunityDbContext>();
        builder.UseCommunityPostgres("Host=localhost;Database=atlas_design");
        return new CommunityDbContext(builder.Options);
    }
}
