using Atlas.Modules.Planner.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Atlas.Modules.Planner.Persistence;

/// <summary>Owns the <c>planner</c> schema: AI plans with their revisions and chat, AI consent and AI use, and the trip assistant's conversations.</summary>
public sealed class PlannerDbContext(DbContextOptions<PlannerDbContext> options) : DbContext(options)
{
    public const string Schema = "planner";

    internal DbSet<Plan> Plans => Set<Plan>();

    internal DbSet<PlanRevision> Revisions => Set<PlanRevision>();

    internal DbSet<PlanMessage> Messages => Set<PlanMessage>();

    internal DbSet<AssistantMessage> AssistantMessages => Set<AssistantMessage>();

    internal DbSet<AssistantProposal> AssistantProposals => Set<AssistantProposal>();

    internal DbSet<AiUse> AiUses => Set<AiUse>();

    internal DbSet<AiConsentRecord> Consents => Set<AiConsentRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);

        modelBuilder.Entity<Plan>(e =>
        {
            e.ToTable("plans", t =>
            {
                t.HasCheckConstraint("ck_plans_days", $"day_count BETWEEN 1 AND {Itinerary.MaxDays}");
                t.HasCheckConstraint("ck_plans_travellers", $"travellers BETWEEN 1 AND {Plan.MaxTravellers}");
                t.HasCheckConstraint("ck_plans_currency", "currency ~ '^[A-Z]{3}$'");
                t.HasCheckConstraint("ck_plans_budget", "budget IS NULL OR budget > 0");
                t.HasCheckConstraint("ck_plans_pace", "pace IN ('relaxed','balanced','full')");
            });
            e.HasKey(p => p.Id);
            e.Property(p => p.DestinationSlug).HasMaxLength(100);
            e.Property(p => p.DestinationName).HasMaxLength(200);
            e.Property(p => p.CountryName).HasMaxLength(100);
            e.Property(p => p.Budget).HasPrecision(19, 4);
            e.Property(p => p.Currency).HasMaxLength(3).IsFixedLength();
            e.Property(p => p.Pace).HasMaxLength(10);
            e.Property(p => p.Notes).HasMaxLength(Plan.MaxNotes);
            e.Property(p => p.Steps).HasColumnType("jsonb");
            e.Property(p => p.Version).IsRowVersion();
            e.HasIndex(p => new { p.UserId, p.UpdatedAt });
            e.HasMany(p => p.Revisions).WithOne().HasForeignKey(r => r.PlanId).OnDelete(DeleteBehavior.Cascade);
            e.HasMany(p => p.Messages).WithOne().HasForeignKey(m => m.PlanId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlanRevision>(e =>
        {
            e.ToTable("plan_revisions", t => t.HasCheckConstraint("ck_plan_revisions_source", "source IN ('ai','catalogue','person','undo')"));
            e.HasKey(r => new { r.PlanId, r.Number });
            e.Property(r => r.Source).HasMaxLength(10);
            e.Property(r => r.Payload).HasColumnType("jsonb");
        });

        modelBuilder.Entity<PlanMessage>(e =>
        {
            e.ToTable("plan_messages");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Text).HasMaxLength(PlanMessage.MaxText);
            e.HasIndex(m => new { m.PlanId, m.CreatedAt });
        });

        modelBuilder.Entity<AssistantMessage>(e =>
        {
            e.ToTable("assistant_messages");
            e.HasKey(m => m.Id);
            e.Property(m => m.Id).ValueGeneratedNever();
            e.Property(m => m.Text).HasMaxLength(AssistantMessage.MaxText);
            e.Property(m => m.Sources).HasColumnType("jsonb");
            e.HasIndex(m => new { m.UserId, m.TripId, m.CreatedAt });
            e.HasIndex(m => m.TripId);
            e.HasMany(m => m.Proposals).WithOne().HasForeignKey(p => p.MessageId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<AssistantProposal>(e =>
        {
            e.ToTable("assistant_proposals", t =>
            {
                t.HasCheckConstraint("ck_assistant_proposals_status", "status IN ('pending','applied','dismissed','failed')");
                // Adding has no item, and everything else has one.
                t.HasCheckConstraint("ck_assistant_proposals_shape", "(item_id IS NULL) = (before IS NULL) AND (item_id IS NULL) = (item_version IS NULL) AND (before IS NOT NULL OR after IS NOT NULL)");
            });
            e.HasKey(p => p.Id);
            e.Property(p => p.Id).ValueGeneratedNever();
            e.Property(p => p.Before).HasColumnType("jsonb");
            e.Property(p => p.After).HasColumnType("jsonb");
            e.Property(p => p.Status).HasMaxLength(10);
        });

        modelBuilder.Entity<AiUse>(e =>
        {
            e.ToTable("ai_uses");
            e.HasKey(u => u.Id);
            e.Property(u => u.Task).HasMaxLength(40);
            e.Property(u => u.Outcome).HasMaxLength(30);
            e.Property(u => u.Provider).HasMaxLength(40);
            e.Property(u => u.Model).HasMaxLength(200);
            e.HasIndex(u => new { u.UserId, u.At });
        });

        modelBuilder.Entity<AiConsentRecord>(e =>
        {
            e.ToTable("ai_consents");
            e.HasKey(c => new { c.UserId, c.Feature });
            e.Property(c => c.Feature).HasMaxLength(40);
            e.Property(c => c.NoticeVersion).HasMaxLength(20);
            e.Ignore(c => c.IsCurrent);
        });
    }
}

/// <summary>Used only by `dotnet ef` to generate migrations; EF never opens this connection.</summary>
internal sealed class PlannerDesignTimeFactory : IDesignTimeDbContextFactory<PlannerDbContext>
{
    public PlannerDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<PlannerDbContext>();
        builder.UsePlannerPostgres("Host=localhost;Database=atlas_design");
        return new PlannerDbContext(builder.Options);
    }
}
