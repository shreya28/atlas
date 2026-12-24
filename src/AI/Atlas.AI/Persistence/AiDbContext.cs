using Atlas.AI.Configuration;
using Atlas.AI.Registry;
using Atlas.AI.Retrieval;
using Atlas.AI.Spending;
using Atlas.AI.Usage;
using Microsoft.EntityFrameworkCore;

namespace Atlas.AI.Persistence;

/// <summary>Owns the <c>ai</c> schema. AI-M1 adds the model registry, AI-M5 the spend ledger, AI-M7 the search index, AI-M9 usage records and evaluation results.</summary>
public sealed class AiDbContext(DbContextOptions<AiDbContext> options) : DbContext(options)
{
    public const string Schema = "ai";

    public DbSet<ModelRecord> Models => Set<ModelRecord>();

    public DbSet<ProviderSpend> Spend => Set<ProviderSpend>();

    public DbSet<IndexedDocument> Documents => Set<IndexedDocument>();

    public DbSet<IndexedChunk> Chunks => Set<IndexedChunk>();

    public DbSet<ChunkVector> Vectors => Set<ChunkVector>();

    public DbSet<UsageRecord> UsageRecords => Set<UsageRecord>();

    public DbSet<EvaluationResult> EvaluationResults => Set<EvaluationResult>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("vector");

        modelBuilder.Entity<ModelRecord>(e =>
        {
            e.ToTable("model_registry", t =>
            {
                t.HasCheckConstraint("ck_model_registry_status", "status IN ('Active','Degraded','Disabled','Deprecated')");
                t.HasCheckConstraint("ck_model_registry_structured_output", "structured_output IN ('None','JsonMode','NativeSchema')");
                t.HasCheckConstraint("ck_model_registry_context", "context_window >= 0");
                t.HasCheckConstraint("ck_model_registry_embedding", "embedding_dimension IS NULL OR embedding_dimension > 0");
            });
            e.HasKey(m => m.Id);
            e.Property(m => m.Provider).HasMaxLength(40);
            e.Property(m => m.ModelId).HasMaxLength(200);
            e.Property(m => m.StructuredOutput).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(m => m.Notes).HasMaxLength(500);
            e.HasIndex(m => new { m.Provider, m.ModelId }).IsUnique();
        });

        modelBuilder.Entity<ProviderSpend>(e =>
        {
            e.ToTable("provider_spend", t => t.HasCheckConstraint("ck_provider_spend_amount", "spent_usd >= 0"));
            e.HasKey(s => new { s.Provider, s.Month });
            e.Property(s => s.Provider).HasMaxLength(40);
            e.Property(s => s.SpentUsd).HasPrecision(19, 10);
        });

        modelBuilder.Entity<IndexedDocument>(e =>
        {
            e.ToTable("documents");
            e.HasKey(d => d.Id);
            e.Property(d => d.Id).ValueGeneratedNever();
            e.Property(d => d.Source).HasMaxLength(40);
            e.Property(d => d.Stamp).HasMaxLength(100);
            e.HasIndex(d => new { d.Source, d.ItemId }).IsUnique();
            e.HasIndex(d => new { d.OwnerId, d.Source });
        });

        // No HNSW or GIN index on purpose: every search first narrows to one owner, and then compares exactly (ADR-0006).
        modelBuilder.Entity<IndexedChunk>(e =>
        {
            e.ToTable("chunks");
            e.HasKey(c => c.Id);
            e.Property(c => c.Id).ValueGeneratedNever();
            e.HasOne<IndexedDocument>().WithMany().HasForeignKey(c => c.DocumentId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(c => new { c.DocumentId, c.Ordinal }).IsUnique();
        });

        modelBuilder.Entity<ChunkVector>(e =>
        {
            e.ToTable("chunk_vectors");
            e.HasKey(v => new { v.ChunkId, v.Model });
            e.Property(v => v.Model).HasMaxLength(241);
            e.Property(v => v.Embedding).HasColumnType($"vector({ChunkVector.Dimension})");
            e.HasOne<IndexedChunk>().WithMany().HasForeignKey(v => v.ChunkId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<UsageRecord>(e =>
        {
            e.ToTable("usage_records", t =>
            {
                t.HasCheckConstraint("ck_usage_records_model", "(provider IS NULL) = (model IS NULL)");
                t.HasCheckConstraint("ck_usage_records_amounts", "latency_ms >= 0 AND input_tokens >= 0 AND output_tokens >= 0 AND cost_usd >= 0");
            });
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.Task).HasMaxLength(60);
            e.Property(r => r.Feature).HasMaxLength(60);
            e.Property(r => r.Provider).HasMaxLength(40);
            e.Property(r => r.Model).HasMaxLength(200);
            e.Property(r => r.Outcome).HasMaxLength(30);
            e.Property(r => r.CostUsd).HasPrecision(19, 10);
            e.HasIndex(r => r.At);
            e.HasIndex(r => r.RequestId).IsUnique().HasFilter("is_final").HasDatabaseName("ix_usage_records_one_final_per_request");
            e.HasIndex(r => r.RequestId, "ix_usage_records_request_id");
        });

        modelBuilder.Entity<EvaluationResult>(e =>
        {
            e.ToTable("evaluation_results");
            e.HasKey(r => r.Id);
            e.Property(r => r.Id).ValueGeneratedNever();
            e.Property(r => r.Suite).HasMaxLength(40);
            e.Property(r => r.Scenario).HasMaxLength(60);
            e.Property(r => r.Provider).HasMaxLength(40);
            e.Property(r => r.Model).HasMaxLength(200);
            e.Property(r => r.Outcome).HasMaxLength(30);
            e.Property(r => r.Scores).HasColumnType("jsonb");
            e.HasIndex(r => new { r.RunId, r.Scenario }).IsUnique();
            e.HasIndex(r => new { r.Suite, r.At });
        });
    }
}
