using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Infrastructure.Persistence.Platform;

/// <summary>Owns the <c>platform</c> schema: outbox, audit log, idempotency keys, data-protection keys.</summary>
public sealed class PlatformDbContext(DbContextOptions<PlatformDbContext> options) : DbContext(options), IDataProtectionKeyContext
{
    public const string Schema = "platform";

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<QueuedEmail> QueuedEmails => Set<QueuedEmail>();

    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    public DbSet<IdempotencyKey> IdempotencyKeys => Set<IdempotencyKey>();

    /// <summary>
    /// ASP.NET Core data-protection key ring (signs session cookies and account tokens). Kept in the database so
    /// sessions survive restarts. Encrypted with a certificate outside the database when one is configured (M13).
    /// </summary>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<OutboxMessage>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Type).HasMaxLength(200);
            b.Property(x => x.Payload).HasColumnType("jsonb");
            b.Property(x => x.Error).HasMaxLength(4000);
            // The dispatcher only scans unprocessed rows, oldest first.
            b.HasIndex(x => x.OccurredAt).HasFilter("processed_at IS NULL");
        });

        modelBuilder.Entity<QueuedEmail>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.NextAttemptAt);
        });

        modelBuilder.Entity<AuditLog>(b =>
        {
            b.ToTable("audit_logs");
            b.HasKey(x => x.Id);
            b.Property(x => x.Action).HasMaxLength(100);
            b.Property(x => x.EntityType).HasMaxLength(100);
            b.Property(x => x.EntityId).HasMaxLength(100);
            b.Property(x => x.Changes).HasColumnType("jsonb");
            b.Property(x => x.IpHash).HasMaxLength(64);
            b.HasIndex(x => new { x.EntityType, x.EntityId, x.At });
            b.HasIndex(x => new { x.ActorId, x.At });
        });

        modelBuilder.Entity<IdempotencyKey>(b =>
        {
            b.HasKey(x => new { x.UserId, x.Key });
            b.Property(x => x.Key).HasMaxLength(100);
            b.Property(x => x.RequestHash).HasMaxLength(64);
            b.HasIndex(x => x.ExpiresAt);
        });

        modelBuilder.Entity<DataProtectionKey>(b => b.ToTable("data_protection_keys"));
    }
}
