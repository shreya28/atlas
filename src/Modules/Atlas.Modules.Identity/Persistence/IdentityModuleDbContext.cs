using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Persistence;

/// <summary>Owns the <c>identity</c> schema: accounts, roles, profiles, preferences, consents.</summary>
public sealed class IdentityModuleDbContext(DbContextOptions<IdentityModuleDbContext> options)
    : IdentityDbContext<AtlasUser, IdentityRole<Guid>, Guid>(options)
{
    public const string Schema = "identity";

    // Fixed ids so the seed is stable across migrations.
    internal static readonly IdentityRole<Guid>[] SeedRoles =
    [
        new() { Id = new Guid("0193f0a0-0000-7000-8000-000000000001"), Name = AtlasRoles.User, NormalizedName = "USER", ConcurrencyStamp = "role-user-v1" },
        new() { Id = new Guid("0193f0a0-0000-7000-8000-000000000002"), Name = AtlasRoles.Moderator, NormalizedName = "MODERATOR", ConcurrencyStamp = "role-moderator-v1" },
        new() { Id = new Guid("0193f0a0-0000-7000-8000-000000000003"), Name = AtlasRoles.Admin, NormalizedName = "ADMIN", ConcurrencyStamp = "role-admin-v1" },
    ];

    public DbSet<UserProfile> Profiles => Set<UserProfile>();

    public DbSet<UserPreferences> Preferences => Set<UserPreferences>();

    public DbSet<UserConsent> Consents => Set<UserConsent>();

    public DbSet<EndedSession> EndedSessions => Set<EndedSession>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);
        builder.HasPostgresExtension("citext");

        builder.Entity<AtlasUser>(e =>
        {
            e.ToTable("users");
            e.HasOne(u => u.Profile).WithOne().HasForeignKey<UserProfile>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(u => u.Preferences).WithOne().HasForeignKey<UserPreferences>(p => p.UserId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(u => u.Consents).WithOne().HasForeignKey(c => c.UserId).OnDelete(DeleteBehavior.Cascade);
        });
        builder.Entity<IdentityRole<Guid>>(e =>
        {
            e.ToTable("roles");
            e.HasData(SeedRoles);
        });
        builder.Entity<IdentityUserRole<Guid>>().ToTable("user_roles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("user_claims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("user_logins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("user_tokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("role_claims");

        builder.Entity<EndedSession>(e =>
        {
            e.ToTable("ended_sessions");
            e.Property(s => s.Id).ValueGeneratedNever();
            e.HasIndex(s => s.EndedAt);
        });

        builder.Entity<UserProfile>(e =>
        {
            e.ToTable("user_profiles");
            e.HasKey(p => p.UserId);
            e.Property(p => p.DisplayName).HasMaxLength(ProfileRules.DisplayNameMax);
            e.Property(p => p.Handle).HasColumnType("citext").HasMaxLength(30);
            e.HasIndex(p => p.Handle).IsUnique();
            e.Property(p => p.Bio).HasMaxLength(ProfileRules.BioMax);
            e.Property(p => p.HomeCity).HasMaxLength(ProfileRules.HomeCityMax);
            e.Property(p => p.Visibility).HasConversion<string>().HasMaxLength(20);
            e.Property(p => p.AvatarBlobName).HasMaxLength(200);
        });

        builder.Entity<UserPreferences>(e =>
        {
            e.ToTable("user_preferences");
            e.HasKey(p => p.UserId);
            e.Property(p => p.Currency).HasMaxLength(3);
            e.Property(p => p.DistanceUnit).HasConversion<string>().HasMaxLength(20);
        });

        builder.Entity<UserConsent>(e =>
        {
            e.ToTable("user_consents");
            e.HasKey(c => c.Id);
            e.Property(c => c.ConsentType).HasMaxLength(40);
            e.Property(c => c.Version).HasMaxLength(20);
            e.HasIndex(c => new { c.UserId, c.ConsentType });
        });
    }
}
