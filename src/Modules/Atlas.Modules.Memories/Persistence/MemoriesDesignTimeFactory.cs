using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Memories.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class MemoriesDesignTimeFactory : IDesignTimeDbContextFactory<MemoriesDbContext>
{
    public MemoriesDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<MemoriesDbContext>();
        builder.UseMemoriesPostgres("Host=localhost;Database=atlas_design");
        return new MemoriesDbContext(builder.Options);
    }
}
