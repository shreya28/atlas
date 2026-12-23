using System.Text.Json;
using Atlas.Modules.Community.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Atlas.Modules.Community.Persistence;

/// <summary>Owns the <c>community</c> schema.</summary>
public sealed class CommunityDbContext(DbContextOptions<CommunityDbContext> options) : DbContext(options)
{
    public const string Schema = "community";

    public DbSet<Post> Posts => Set<Post>();

    public DbSet<PostPhoto> Photos => Set<PostPhoto>();

    public DbSet<Comment> Comments => Set<Comment>();

    public DbSet<Like> Likes => Set<Like>();

    public DbSet<SavedPost> SavedPosts => Set<SavedPost>();

    public DbSet<Follow> Follows => Set<Follow>();

    public DbSet<Block> Blocks => Set<Block>();

    public DbSet<SharedList> Collections => Set<SharedList>();

    public DbSet<SharedListItem> CollectionItems => Set<SharedListItem>();

    public DbSet<Report> Reports => Set<Report>();

    public DbSet<Suspension> Suspensions => Set<Suspension>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Post>(e =>
        {
            e.ToTable("posts", t => t.HasCheckConstraint("ck_posts_itinerary", "(kind = 'Itinerary') = (itinerary IS NOT NULL)"));
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.Kind).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.Audience).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.Title).HasMaxLength(Post.MaxTitle);
            e.Property(p => p.Body).HasMaxLength(Post.MaxBody);
            e.Property(p => p.PlaceSlug).HasMaxLength(120);
            e.Property(p => p.PlaceName).HasMaxLength(200);
            e.Property(p => p.Revision).IsConcurrencyToken();
            e.Property(p => p.Itinerary).HasColumnType("jsonb").HasConversion(
                i => JsonSerializer.Serialize(i, JsonSerializerOptions.Web),
                s => JsonSerializer.Deserialize<Itinerary>(s, JsonSerializerOptions.Web)!,
                new ValueComparer<Itinerary>((a, b) => ReferenceEquals(a, b), i => i.GetHashCode(), i => i));
            e.HasMany(p => p.Photos).WithOne().HasForeignKey(x => x.PostId).OnDelete(DeleteBehavior.Cascade);

            // One index for each way of reading: a feed page is a short walk along one of them, however much there is.
            // The first two are on the same columns, so they need their names here: without, EF takes them for one index.
            e.HasIndex(p => new { p.PublishedAt, p.Id }, "ix_posts_public").IsDescending().HasFilter("audience = 'Public' AND removed_at IS NULL").HasDatabaseName("ix_posts_public");
            e.HasIndex(p => new { p.PublishedAt, p.Id }, "ix_posts_public_guides").IsDescending().HasFilter("audience = 'Public' AND removed_at IS NULL AND kind <> 'Post'").HasDatabaseName("ix_posts_public_guides");
            e.HasIndex(p => new { p.AuthorId, p.PublishedAt, p.Id }).IsDescending(false, true, true);
            e.HasIndex(p => new { p.PlaceSlug, p.PublishedAt, p.Id }).IsDescending(false, true, true).HasFilter("place_slug IS NOT NULL");
        });

        modelBuilder.Entity<PostPhoto>(e =>
        {
            e.ToTable("post_photos");
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.Description).HasMaxLength(PostPhoto.MaxDescription);
            e.HasIndex(p => new { p.PostId, p.Position });
        });

        modelBuilder.Entity<Comment>(e =>
        {
            e.ToTable("comments");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.Body).HasMaxLength(Comment.MaxBody);
            e.HasOne<Post>().WithMany().HasForeignKey(c => c.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Comment>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.PostId, c.CreatedAt, c.Id });
            e.HasIndex(c => c.ParentId);
            e.HasIndex(c => c.AuthorId);
        });

        modelBuilder.Entity<Like>(e =>
        {
            e.ToTable("likes");
            e.HasKey(l => new { l.PostId, l.UserId });
            e.HasOne<Post>().WithMany().HasForeignKey(l => l.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => l.UserId);
        });

        modelBuilder.Entity<SavedPost>(e =>
        {
            e.ToTable("saved_posts");
            e.HasKey(s => new { s.UserId, s.PostId });
            e.HasOne<Post>().WithMany().HasForeignKey(s => s.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => s.PostId);
        });

        modelBuilder.Entity<Follow>(e =>
        {
            e.ToTable("follows", t => t.HasCheckConstraint("ck_follows_other", "follower_id <> followee_id"));
            e.HasKey(f => new { f.FollowerId, f.FolloweeId });
            e.HasIndex(f => f.FolloweeId);
        });

        modelBuilder.Entity<Block>(e =>
        {
            e.ToTable("blocks", t => t.HasCheckConstraint("ck_blocks_other", "blocker_id <> blocked_id"));
            e.HasKey(b => new { b.BlockerId, b.BlockedId });
            e.HasIndex(b => b.BlockedId);
        });

        modelBuilder.Entity<SharedList>(e =>
        {
            e.ToTable("collections");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).ValueGeneratedNever();
            e.Property(c => c.Title).HasMaxLength(SharedList.MaxTitle);
            e.Property(c => c.Description).HasMaxLength(SharedList.MaxDescription);
            e.Property(c => c.Audience).HasConversion<string>().HasMaxLength(20);
            e.Property(c => c.Version).IsRowVersion();
            e.HasIndex(c => new { c.OwnerId, c.CreatedAt });
            e.HasIndex(c => new { c.CreatedAt, c.Id }).IsDescending().HasFilter("audience = 'Public' AND removed_at IS NULL").HasDatabaseName("ix_collections_public");
        });

        modelBuilder.Entity<SharedListItem>(e =>
        {
            e.ToTable("collection_items", t => t.HasCheckConstraint("ck_collection_items_one", "num_nonnulls(place_slug, post_id) = 1"));
            e.HasKey(i => i.Id);
            e.Property(i => i.Id).ValueGeneratedNever();
            e.Property(i => i.PlaceSlug).HasMaxLength(120);
            e.Property(i => i.PlaceName).HasMaxLength(200);
            e.Property(i => i.PlaceCountry).HasMaxLength(120);
            e.HasOne<SharedList>().WithMany().HasForeignKey(i => i.CollectionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Post>().WithMany().HasForeignKey(i => i.PostId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(i => new { i.CollectionId, i.PlaceSlug }).IsUnique();
            e.HasIndex(i => new { i.CollectionId, i.PostId }).IsUnique();
            e.HasIndex(i => i.PostId);
        });

        modelBuilder.Entity<Report>(e =>
        {
            e.ToTable("reports");
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.SubjectType).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Reason).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(r => r.Details).HasMaxLength(Report.MaxDetails);
            e.HasIndex(r => new { r.ReporterId, r.SubjectType, r.SubjectId }).IsUnique().HasFilter("status = 'Open'").HasDatabaseName("ux_reports_open");
            e.HasIndex(r => new { r.Status, r.CreatedAt });
            e.HasIndex(r => new { r.SubjectType, r.SubjectId });
            e.HasIndex(r => r.SubjectOwnerId);
        });

        modelBuilder.Entity<Suspension>(e =>
        {
            e.ToTable("suspensions");
            e.HasKey(s => s.UserId);
        });
    }
}
