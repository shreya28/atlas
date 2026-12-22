using Atlas.Modules.Destinations.Domain;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Persistence;

/// <summary>Owns the <c>destinations</c> schema: the curated catalogue and its sights, plus each person's saved and visited places and collections.</summary>
public sealed class DestinationsDbContext(DbContextOptions<DestinationsDbContext> options) : DbContext(options)
{
    public const string Schema = "destinations";

    public DbSet<Country> Countries => Set<Country>();

    public DbSet<Destination> Destinations => Set<Destination>();

    public DbSet<SavedPlace> SavedPlaces => Set<SavedPlace>();

    public DbSet<PlaceList> Collections => Set<PlaceList>();

    public DbSet<CollectionItem> CollectionItems => Set<CollectionItem>();

    public DbSet<Attraction> Attractions => Set<Attraction>();

    public DbSet<VisitedPlace> VisitedPlaces => Set<VisitedPlace>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("postgis");
        modelBuilder.HasPostgresExtension("pg_trgm");

        modelBuilder.Entity<Country>(e =>
        {
            e.ToTable("countries", t => t.HasCheckConstraint("ck_countries_code", "code ~ '^[A-Z]{2}$'"));
            e.HasKey(c => c.Code);
            e.Property(c => c.Code).HasMaxLength(2).IsFixedLength();
            e.Property(c => c.Name).HasMaxLength(100);
            e.Property(c => c.Continent).HasMaxLength(20);
            e.Property(c => c.Currency).HasMaxLength(3);
            e.Property(c => c.WikidataId).HasMaxLength(20);
        });

        modelBuilder.Entity<Destination>(e =>
        {
            e.ToTable("destinations", t =>
            {
                t.HasCheckConstraint("ck_destinations_budget_level", "budget_level BETWEEN 1 AND 4");
                t.HasCheckConstraint("ck_destinations_best_months", "best_months <@ ARRAY[1,2,3,4,5,6,7,8,9,10,11,12]::smallint[]");
                t.HasCheckConstraint("ck_destinations_slug", "slug ~ '^[a-z0-9]+(-[a-z0-9]+)*$'");
            });
            e.HasKey(d => d.Id);
            e.Property(d => d.Slug).HasMaxLength(80);
            e.HasIndex(d => d.Slug).IsUnique();
            e.Property(d => d.Name).HasMaxLength(100);
            e.Property(d => d.Kind).HasMaxLength(20);
            e.Property(d => d.CountryCode).HasMaxLength(2).IsFixedLength();
            e.HasOne(d => d.Country).WithMany().HasForeignKey(d => d.CountryCode).OnDelete(DeleteBehavior.Restrict);
            e.Property(d => d.Location).HasColumnType("geography (point, 4326)");
            e.HasIndex(d => d.Location).HasMethod("gist");
            e.Property(d => d.Summary).HasMaxLength(400);
            e.Property(d => d.BestMonths).HasColumnType("smallint[]");
            e.HasIndex(d => d.BestMonths).HasMethod("gin");
            e.HasIndex(d => d.Styles).HasMethod("gin");
            e.HasIndex(d => d.BudgetLevel);
            e.HasIndex(d => d.CountryCode);
            e.Property(d => d.WikidataId).HasMaxLength(20);
            e.Property(d => d.SearchName).HasMaxLength(100);
            e.HasIndex(d => d.SearchName).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.Property(d => d.SearchKeywords).HasMaxLength(300);

            // Full-text search: name weighs most, then country/continent/kind, then the summary (stemmed).
            e.Property<NpgsqlTypes.NpgsqlTsVector>("SearchVector")
                .HasComputedColumnSql(
                    "setweight(to_tsvector('simple', search_name), 'A') || " +
                    "setweight(to_tsvector('simple', search_keywords), 'B') || " +
                    "setweight(to_tsvector('english', summary), 'C')",
                    stored: true);
            e.HasIndex("SearchVector").HasMethod("gin");
        });

        modelBuilder.Entity<SavedPlace>(e =>
        {
            e.ToTable("saved_places");
            e.HasKey(s => new { s.UserId, s.DestinationId });
            e.HasOne(s => s.Destination).WithMany().HasForeignKey(s => s.DestinationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(s => new { s.UserId, s.SavedAt });
        });

        modelBuilder.Entity<PlaceList>(e =>
        {
            e.ToTable("collections");
            e.HasKey(c => c.Id);
            e.Property(c => c.Name).HasMaxLength(PlaceList.NameMax);
            e.Property(c => c.Description).HasMaxLength(PlaceList.DescriptionMax);
            e.HasIndex(c => new { c.OwnerId, c.UpdatedAt });
            e.HasMany(c => c.Items).WithOne().HasForeignKey(i => i.CollectionId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CollectionItem>(e =>
        {
            e.ToTable("collection_items");
            e.HasKey(i => new { i.CollectionId, i.DestinationId });
            e.HasOne(i => i.Destination).WithMany().HasForeignKey(i => i.DestinationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(i => i.DestinationId);
        });

        modelBuilder.Entity<Attraction>(e =>
        {
            e.ToTable("attractions", t => t.HasCheckConstraint("ck_attractions_kind", "kind IN ('museum', 'worship', 'historic', 'nature', 'landmark')"));
            e.HasKey(a => a.Id);
            e.Property(a => a.Name).HasMaxLength(200);
            e.Property(a => a.Kind).HasMaxLength(20);
            e.Property(a => a.Description).HasMaxLength(400);
            e.Property(a => a.WikidataId).HasMaxLength(20);
            e.HasIndex(a => a.WikidataId).IsUnique();
            e.Property(a => a.Location).HasColumnType("geography (point, 4326)");
            e.HasIndex(a => a.Location).HasMethod("gist");
            e.HasOne(a => a.Destination).WithMany().HasForeignKey(a => a.DestinationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(a => a.DestinationId);
        });

        modelBuilder.Entity<VisitedPlace>(e =>
        {
            e.ToTable("visited_places", t => t.HasCheckConstraint("ck_visited_places_year", $"year IS NULL OR year BETWEEN {VisitedPlace.EarliestYear} AND 2100"));
            e.HasKey(v => new { v.UserId, v.DestinationId });
            e.HasOne(v => v.Destination).WithMany().HasForeignKey(v => v.DestinationId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(v => new { v.UserId, v.MarkedAt });
        });
    }
}
