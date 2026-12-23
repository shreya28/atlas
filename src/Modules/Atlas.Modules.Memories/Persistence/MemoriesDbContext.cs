using Atlas.Modules.Memories.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Memories.Persistence;

/// <summary>Owns the <c>memories</c> schema.</summary>
public sealed class MemoriesDbContext(DbContextOptions<MemoriesDbContext> options) : DbContext(options)
{
    public const string Schema = "memories";

    public DbSet<Journal> Journals => Set<Journal>();

    public DbSet<JournalEntry> Entries => Set<JournalEntry>();

    public DbSet<MediaItem> Media => Set<MediaItem>();

    public DbSet<Album> Albums => Set<Album>();

    public DbSet<AlbumItem> AlbumItems => Set<AlbumItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Journal>(e =>
        {
            e.ToTable("journals", t => t.HasCheckConstraint("ck_journals_shared", "visibility <> 'Trip' OR trip_id IS NOT NULL"));
            e.HasKey(j => j.Id);
            e.Property(j => j.Id).ValueGeneratedNever();
            e.Property(j => j.Title).HasMaxLength(Journal.MaxTitle);
            e.Property(j => j.Visibility).HasConversion<string>().HasMaxLength(20);
            e.Property(j => j.Version).IsRowVersion();
            e.HasIndex(j => j.OwnerId);
            e.HasIndex(j => j.TripId);
        });

        modelBuilder.Entity<JournalEntry>(e =>
        {
            e.ToTable("journal_entries");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.Title).HasMaxLength(JournalEntry.MaxTitle);
            e.Property(x => x.Body).HasMaxLength(JournalEntry.MaxBody);
            e.Property(x => x.PlaceName).HasMaxLength(MediaItem.MaxPlace);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Journal>().WithMany().HasForeignKey(x => x.JournalId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.JournalId, x.HappenedOn });
        });

        modelBuilder.Entity<MediaItem>(e =>
        {
            e.ToTable("media", t => t.HasCheckConstraint("ck_media_location", "(latitude IS NULL) = (longitude IS NULL)"));
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.Caption).HasMaxLength(MediaItem.MaxCaption);
            e.Property(m => m.PlaceName).HasMaxLength(MediaItem.MaxPlace);
            e.HasOne<JournalEntry>().WithMany().HasForeignKey(m => m.EntryId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(m => new { m.OwnerId, m.TakenOn, m.Id }).IsDescending(false, true, true);
            e.HasIndex(m => m.EntryId);
            e.HasIndex(m => m.TripId);
            e.HasIndex(m => new { m.OwnerId, m.RequestKey }).IsUnique().HasFilter("request_key IS NOT NULL").HasDatabaseName("ux_media_request_key");
        });

        modelBuilder.Entity<Album>(e =>
        {
            e.ToTable("albums", t => t.HasCheckConstraint("ck_albums_shared", "visibility <> 'Trip' OR trip_id IS NOT NULL"));
            e.HasKey(a => a.Id);
            e.Property(a => a.Id).ValueGeneratedNever();
            e.Property(a => a.Title).HasMaxLength(Album.MaxTitle);
            e.Property(a => a.Visibility).HasConversion<string>().HasMaxLength(20);
            e.Property(a => a.Version).IsRowVersion();
            e.HasIndex(a => a.OwnerId);
            e.HasIndex(a => a.TripId);
        });

        modelBuilder.Entity<AlbumItem>(e =>
        {
            e.ToTable("album_items");
            e.HasKey(i => new { i.AlbumId, i.MediaId });
            e.HasOne<Album>().WithMany().HasForeignKey(i => i.AlbumId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<MediaItem>().WithMany().HasForeignKey(i => i.MediaId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(i => i.MediaId);
        });
    }
}
