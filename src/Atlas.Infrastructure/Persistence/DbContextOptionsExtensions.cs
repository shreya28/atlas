using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Atlas.Infrastructure.Persistence;

public static class AtlasDbContextOptions
{
    /// <summary>Shared Npgsql settings: snake_case names, per-schema migrations history, retry on transient errors.</summary>
    public static DbContextOptionsBuilder UseAtlasPostgres(this DbContextOptionsBuilder builder, string connectionString, string schema)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .UseNpgsql(connectionString, npgsql => ConfigureNpgsql(npgsql, schema))
            .UseSnakeCaseNamingConvention();
    }

    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql, string schema)
    {
        ArgumentNullException.ThrowIfNull(npgsql);
        npgsql.MigrationsHistoryTable("__ef_migrations_history", schema);
        npgsql.MigrationsAssembly(typeof(AtlasDbContextOptions).Assembly.FullName);
    }
}
