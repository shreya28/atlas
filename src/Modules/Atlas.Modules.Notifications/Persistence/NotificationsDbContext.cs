using Atlas.Modules.Notifications.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Notifications.Persistence;

/// <summary>Owns the <c>notifications</c> schema.</summary>
public sealed class NotificationsDbContext(DbContextOptions<NotificationsDbContext> options) : DbContext(options)
{
    public const string Schema = "notifications";

    public DbSet<Notification> Notifications => Set<Notification>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Notification>(e =>
        {
            e.ToTable("notifications", t => t.HasCheckConstraint("ck_notifications_link", "link IS NULL OR (link LIKE '/%' AND link NOT LIKE '//%')"));
            e.HasKey(n => n.Id);
            e.Property(n => n.Kind).HasMaxLength(40);
            e.Property(n => n.Text).HasMaxLength(Notification.MaxText);
            e.Property(n => n.Link).HasMaxLength(200);
            e.Property(n => n.GroupKey).HasMaxLength(100);
            e.HasIndex(n => new { n.UserId, n.CreatedAt }).IsDescending(false, true);
            e.HasIndex(n => n.ActorId);

            // At most one unread line per group; also what the upsert in Notifier relies on.
            e.HasIndex(n => new { n.UserId, n.GroupKey }).IsUnique().HasFilter("read_at IS NULL AND group_key IS NOT NULL").HasDatabaseName("ux_notifications_unread_group");
        });
    }
}
