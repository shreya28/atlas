using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Notifications.Persistence;

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class NotificationsDesignTimeFactory : IDesignTimeDbContextFactory<NotificationsDbContext>
{
    public NotificationsDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<NotificationsDbContext>();
        builder.UseNotificationsPostgres("Host=localhost;Database=atlas_design");
        return new NotificationsDbContext(builder.Options);
    }
}
