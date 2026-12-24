using Microsoft.EntityFrameworkCore;

namespace Atlas.Infrastructure.Persistence.Platform;

/// <summary>
/// The API's own database account (M13): it can read and change rows, but not tables, accounts or files on the server.
/// Only migrations use the owner's account.
/// </summary>
public static class AppAccount
{
    public static async Task ApplyAsync(PlatformDbContext db, string name, string password, IEnumerable<string> schemas, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(schemas);
        // Names and passwords can't be parameters of these statements, so PostgreSQL itself quotes them.
        var statements = await db.Database.SqlQuery<string>($"""
            SELECT format(CASE WHEN EXISTS (SELECT 1 FROM pg_roles WHERE rolname = {name}) THEN 'ALTER' ELSE 'CREATE' END
                || ' ROLE %I LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD %L', {name}::text, {password}::text) AS "Value"
            UNION ALL
            SELECT format(s.grant_text, n.nspname, {name}::text)
            FROM pg_namespace n
            CROSS JOIN (VALUES ('GRANT USAGE ON SCHEMA %1$I TO %2$I'), ('GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA %1$I TO %2$I'), ('GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA %1$I TO %2$I')) AS s(grant_text)
            WHERE n.nspname = ANY({schemas.ToArray()})
            """).ToListAsync(ct).ConfigureAwait(false);
        foreach (var statement in statements.OrderBy(s => s.StartsWith("GRANT", StringComparison.Ordinal)))
        {
#pragma warning disable EF1002 // Made and quoted by PostgreSQL's own format() above.
            await db.Database.ExecuteSqlRawAsync(statement.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal), ct).ConfigureAwait(false);
#pragma warning restore EF1002
        }
    }
}
