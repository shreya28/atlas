using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Atlas.Infrastructure.Persistence;

public static class AtlasDbContextOptions
{
    /// <summary>
    /// Shared Npgsql settings: snake_case names and a per-schema migrations history.
    /// Each module keeps its migrations in its own assembly; pass it as <paramref name="migrationsAssembly"/>.
    /// </summary>
    public static DbContextOptionsBuilder UseAtlasPostgres(
        this DbContextOptionsBuilder builder,
        string connectionString,
        string schema,
        Assembly? migrationsAssembly = null,
        Action<NpgsqlDbContextOptionsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder
            .UseNpgsql(connectionString, npgsql =>
            {
                ConfigureNpgsql(npgsql, schema, migrationsAssembly);
                configure?.Invoke(npgsql);
            })
            .UseSnakeCaseNamingConvention();
    }

    public static void ConfigureNpgsql(NpgsqlDbContextOptionsBuilder npgsql, string schema, Assembly? migrationsAssembly = null)
    {
        ArgumentNullException.ThrowIfNull(npgsql);
        npgsql.MigrationsHistoryTable("__ef_migrations_history", schema);
        npgsql.MigrationsAssembly((migrationsAssembly ?? typeof(AtlasDbContextOptions).Assembly).FullName);
    }
}
