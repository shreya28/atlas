using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.Modules.Destinations.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using NpgsqlTypes;

namespace Atlas.Modules.Destinations.Features;

/// <summary>Search terms after validation. <see cref="Folded"/> is <see cref="Seed.CatalogueSeeder.Fold"/> of the text.</summary>
internal sealed record CatalogueFilter(
    string? Text,
    string? Folded,
    int? BudgetMax,
    string? Continent,
    string? Country,
    IReadOnlyList<string> Styles,
    int? Month)
{
    /// <summary>Changes whenever a filter changes, so a cursor from another search is refused.</summary>
    public string Fingerprint()
    {
        var raw = string.Join('|', Folded, BudgetMax, Continent, Country, string.Join(',', Styles), Month);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)), 0, 6);
    }
}

internal enum CatalogueSort
{
    Relevance,
    Name,
    Budget,
}

/// <summary>Position after the last row of a page (keyset pagination). Opaque to clients.</summary>
internal sealed record CatalogueCursor(CatalogueSort Sort, string Filter, string Slug, string SearchName, int Budget, decimal Score)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Encode() => Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(this, Json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static CatalogueCursor? TryDecode(string value)
    {
        try
        {
            var base64 = value.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');
            return JsonSerializer.Deserialize<CatalogueCursor>(Convert.FromBase64String(base64), Json);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// Hand-written SQL for search, where full-text ranking, trigram similarity and keyset paging meet.
/// Every value is a parameter; only fixed fragments are concatenated. Plans are recorded in docs/DATABASE_DESIGN.md.
/// </summary>
internal sealed partial class CatalogueSql(DestinationsDbContext db)
{
    private const string CardColumns = """
        d.slug, d.name, d.kind, d.country_code, c.name AS country_name, c.continent, d.summary, d.budget_level,
        d.best_months, d.styles, ST_Y(d.location::geometry) AS latitude, ST_X(d.location::geometry) AS longitude
        """;

    public async Task<(List<(DestinationCard Card, string SearchName, decimal Score)> Rows, int Total)> SearchAsync(
        CatalogueFilter filter, CatalogueSort sort, CatalogueCursor? after, int take, Guid? viewer, CancellationToken ct)
    {
        var parameters = new List<NpgsqlParameter>();
        var where = BuildWhere(filter, parameters);
        var score = filter.Folded is null
            ? "0::numeric"
            : """
              round((ts_rank(d.search_vector, websearch_to_tsquery('simple', @folded))
                   + ts_rank(d.search_vector, websearch_to_tsquery('english', @text))
                   + similarity(d.search_name, @folded)
                   + CASE WHEN d.search_name LIKE @prefix THEN 1 ELSE 0 END)::numeric, 6)
              """;
        var saved = viewer is null
            ? "false"
            : "EXISTS (SELECT 1 FROM destinations.saved_places s WHERE s.user_id = @viewer AND s.destination_id = d.id)";
        if (viewer is not null)
        {
            parameters.Add(new NpgsqlParameter("viewer", viewer.Value));
        }

        var (order, keyset) = sort switch
        {
            CatalogueSort.Relevance => ("r.score DESC, r.slug", "(r.score < @c_score OR (r.score = @c_score AND r.slug > @c_slug))"),
            CatalogueSort.Budget => ("r.budget_level, r.search_name, r.slug", "(r.budget_level, r.search_name, r.slug) > (@c_budget, @c_name, @c_slug)"),
            _ => ("r.search_name, r.slug", "(r.search_name, r.slug) > (@c_name, @c_slug)"),
        };
        var pageParameters = new List<NpgsqlParameter>(parameters.Select(p => p.Clone()));
        if (after is not null)
        {
            pageParameters.Add(new NpgsqlParameter("c_score", after.Score));
            pageParameters.Add(new NpgsqlParameter("c_slug", after.Slug));
            pageParameters.Add(new NpgsqlParameter("c_name", after.SearchName));
            pageParameters.Add(new NpgsqlParameter("c_budget", (short)after.Budget));
        }

        pageParameters.Add(new NpgsqlParameter("take", take));
        var sql = $"""
            SELECT * FROM (
                SELECT {CardColumns}, {saved} AS is_saved, {score} AS score, d.search_name
                FROM destinations.destinations d
                JOIN destinations.countries c ON c.code = d.country_code
                WHERE {where}
            ) r
            WHERE {(after is null ? "true" : keyset)}
            ORDER BY {order}
            LIMIT @take
            """;

        var rows = new List<(DestinationCard, string, decimal)>();
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using (var command = Command(connection, sql, pageParameters))
        await using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                rows.Add((ReadCard(reader), reader.GetString(reader.GetOrdinal("search_name")), reader.GetDecimal(reader.GetOrdinal("score"))));
            }
        }

        await using var count = Command(connection, $"""
            SELECT count(*)::int FROM destinations.destinations d
            JOIN destinations.countries c ON c.code = d.country_code
            WHERE {where}
            """, parameters);
        var total = (int)(await count.ExecuteScalarAsync(ct).ConfigureAwait(false))!;
        return (rows, total);
    }

    /// <summary>Closest places by great-circle distance, using the GiST index (KNN on geography).</summary>
    public async Task<List<NearbyPlace>> NearbyAsync(Guid destinationId, int take, Guid? viewer, CancellationToken ct)
    {
        var parameters = new List<NpgsqlParameter> { new("id", destinationId), new("take", take) };
        var saved = viewer is null ? "false" : "EXISTS (SELECT 1 FROM destinations.saved_places s WHERE s.user_id = @viewer AND s.destination_id = d.id)";
        if (viewer is not null)
        {
            parameters.Add(new NpgsqlParameter("viewer", viewer.Value));
        }

        var sql = $"""
            SELECT {CardColumns}, {saved} AS is_saved, ST_Distance(d.location, t.location) / 1000.0 AS distance_km
            FROM destinations.destinations t
            JOIN destinations.destinations d ON d.id <> t.id
            JOIN destinations.countries c ON c.code = d.country_code
            WHERE t.id = @id
            ORDER BY d.location <-> t.location
            LIMIT @take
            """;
        var result = new List<NearbyPlace>();
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(new NearbyPlace(ReadCard(reader), Math.Round(reader.GetDouble(reader.GetOrdinal("distance_km")), 1)));
        }

        return result;
    }

    public async Task<Dictionary<Guid, DestinationCard>> CardsAsync(Guid[] ids, Guid? viewer, CancellationToken ct)
    {
        var result = new Dictionary<Guid, DestinationCard>();
        if (ids.Length == 0)
        {
            return result;
        }

        var parameters = new List<NpgsqlParameter> { new("ids", ids) };
        var saved = viewer is null ? "false" : "EXISTS (SELECT 1 FROM destinations.saved_places s WHERE s.user_id = @viewer AND s.destination_id = d.id)";
        if (viewer is not null)
        {
            parameters.Add(new NpgsqlParameter("viewer", viewer.Value));
        }

        var sql = $"""
            SELECT d.id, {CardColumns}, {saved} AS is_saved
            FROM destinations.destinations d
            JOIN destinations.countries c ON c.code = d.country_code
            WHERE d.id = ANY(@ids)
            """;
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result[reader.GetGuid(0)] = ReadCard(reader);
        }

        return result;
    }

    internal static string BuildWhere(CatalogueFilter filter, List<NpgsqlParameter> parameters)
    {
        var clauses = new List<string> { "true" };
        if (filter.Folded is not null)
        {
            clauses.Add("""
                (d.search_vector @@ websearch_to_tsquery('simple', @folded)
                 OR d.search_vector @@ websearch_to_tsquery('english', @text)
                 OR d.search_name % @folded
                 OR d.search_name LIKE @prefix)
                """);
            parameters.Add(new NpgsqlParameter("folded", filter.Folded));
            parameters.Add(new NpgsqlParameter("text", filter.Text));
            parameters.Add(new NpgsqlParameter("prefix", EscapeLike(filter.Folded) + "%"));
        }

        if (filter.BudgetMax is { } budget)
        {
            clauses.Add("d.budget_level <= @budget");
            parameters.Add(new NpgsqlParameter("budget", (short)budget));
        }

        if (filter.Continent is not null)
        {
            clauses.Add("c.continent = @continent");
            parameters.Add(new NpgsqlParameter("continent", filter.Continent));
        }

        if (filter.Country is not null)
        {
            clauses.Add("d.country_code = @country");
            parameters.Add(new NpgsqlParameter("country", filter.Country));
        }

        if (filter.Styles.Count > 0)
        {
            clauses.Add("d.styles @> @styles");
            parameters.Add(new NpgsqlParameter("styles", NpgsqlDbType.Array | NpgsqlDbType.Text) { Value = filter.Styles.ToArray() });
        }

        if (filter.Month is { } month)
        {
            clauses.Add("d.best_months @> ARRAY[@month]::smallint[]");
            parameters.Add(new NpgsqlParameter("month", (short)month));
        }

        return string.Join(" AND ", clauses);
    }

    internal static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal).Replace("%", @"\%", StringComparison.Ordinal).Replace("_", @"\_", StringComparison.Ordinal);

    private static DestinationCard ReadCard(DbDataReader r) => new(
        r.GetString(r.GetOrdinal("slug")),
        r.GetString(r.GetOrdinal("name")),
        r.GetString(r.GetOrdinal("kind")),
        r.GetString(r.GetOrdinal("country_code")),
        r.GetString(r.GetOrdinal("country_name")),
        r.GetString(r.GetOrdinal("continent")),
        r.GetString(r.GetOrdinal("summary")),
        r.GetInt16(r.GetOrdinal("budget_level")),
        [.. r.GetFieldValue<short[]>(r.GetOrdinal("best_months")).Select(m => (int)m)],
        r.GetFieldValue<string[]>(r.GetOrdinal("styles")),
        Math.Round(r.GetDouble(r.GetOrdinal("latitude")), 5),
        Math.Round(r.GetDouble(r.GetOrdinal("longitude")), 5),
        r.GetBoolean(r.GetOrdinal("is_saved")));

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        }

        return connection;
    }

#pragma warning disable CA2100 // SQL text is built from fixed fragments only; every value is a parameter.
    private static NpgsqlCommand Command(NpgsqlConnection connection, string sql, IEnumerable<NpgsqlParameter> parameters)
    {
        var command = new NpgsqlCommand(sql, connection);
        foreach (var p in parameters)
        {
            command.Parameters.Add(p.Clone());
        }

        return command;
    }
#pragma warning restore CA2100
}
