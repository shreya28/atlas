using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.TravelIntelligence.Persistence;

/// <summary>One day of a forecast, in the place's own time.</summary>
public sealed record ForecastDay(DateOnly Date, int Code, double MaxC, double MinC, double? RainMm, int? RainChance, double? WindKmh, TimeOnly? Sunrise, TimeOnly? Sunset);

/// <summary>The last forecast received for a catalogue place. Kept so that there is something to show when the provider doesn't answer.</summary>
public sealed class Forecast
{
    public const int MaxSlug = 100;

    public required string PlaceSlug { get; init; }

    public required string TimeZone { get; set; }

    public required IReadOnlyList<ForecastDay> Days { get; set; }

    public DateTimeOffset FetchedAt { get; set; }
}

/// <summary>Where a government keeps its travel advice for a country, and when it last changed it. Never the advice itself.</summary>
public sealed class AdvicePage
{
    /// <summary>The country's name, or another name for it, in lower case.</summary>
    public required string CountryKey { get; init; }

    public required string Path { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public DateTimeOffset CheckedAt { get; init; }
}

/// <summary>That the people on a trip were told about its weather, so that they are told once. A trip moved to other days may be told again.</summary>
public sealed class TripNotice
{
    public Guid TripId { get; init; }

    public DateOnly StartDate { get; init; }

    public DateTimeOffset SentAt { get; init; }
}

/// <summary>What outside services said about the world. Nothing in here is about a person.</summary>
public sealed class IntelligenceDbContext(DbContextOptions<IntelligenceDbContext> options) : DbContext(options)
{
    public const string Schema = "intelligence";

    public DbSet<Forecast> Forecasts => Set<Forecast>();

    public DbSet<AdvicePage> AdvicePages => Set<AdvicePage>();

    public DbSet<TripNotice> TripNotices => Set<TripNotice>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.Entity<Forecast>(e =>
        {
            e.HasKey(f => f.PlaceSlug);
            e.Property(f => f.PlaceSlug).HasMaxLength(Forecast.MaxSlug);
            e.Property(f => f.TimeZone).HasMaxLength(64);
            e.Property(f => f.Days).HasColumnType("jsonb").HasConversion(
                days => System.Text.Json.JsonSerializer.Serialize(days, System.Text.Json.JsonSerializerOptions.Web),
                json => System.Text.Json.JsonSerializer.Deserialize<List<ForecastDay>>(json, System.Text.Json.JsonSerializerOptions.Web)!);
        });
        modelBuilder.Entity<AdvicePage>(e =>
        {
            e.HasKey(a => a.CountryKey);
            e.Property(a => a.CountryKey).HasMaxLength(100);
            e.Property(a => a.Path).HasMaxLength(200);
        });
        modelBuilder.Entity<TripNotice>(e => e.HasKey(n => new { n.TripId, n.StartDate }));
    }
}
