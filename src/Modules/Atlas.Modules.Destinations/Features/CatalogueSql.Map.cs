using System.Data.Common;
using Npgsql;

namespace Atlas.Modules.Destinations.Features;

/// <summary>Map and distance queries. Distances are PostGIS geography distances (WGS 84 spheroid), in kilometres.</summary>
internal sealed partial class CatalogueSql
{
    private const string AttractionColumns = """
        a.id, a.name, a.kind, a.description, a.wikidata_id,
        ST_Y(a.location::geometry) AS latitude, ST_X(a.location::geometry) AS longitude
        """;

    /// <summary>Every place matching the filters, in the compact shape the map draws. The catalogue is small, so no paging.</summary>
    public async Task<List<MapPlace>> MapPlacesAsync(CatalogueFilter filter, CancellationToken ct)
    {
        var parameters = new List<NpgsqlParameter>();
        var sql = $"""
            SELECT d.slug, d.name, d.kind, d.country_code, d.budget_level,
                   ST_Y(d.location::geometry) AS latitude, ST_X(d.location::geometry) AS longitude
            FROM destinations.destinations d
            JOIN destinations.countries c ON c.code = d.country_code
            WHERE {BuildWhere(filter, parameters)}
            ORDER BY d.slug
            """;
        var result = new List<MapPlace>();
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(new MapPlace(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetInt16(4),
                Math.Round(reader.GetDouble(5), 5), Math.Round(reader.GetDouble(6), 5)));
        }

        return result;
    }

    /// <summary>Sights within <paramref name="radiusKm"/> of a place (<c>ST_DWithin</c> on the GiST index), closest first.</summary>
    public async Task<List<AttractionResponse>> AttractionsNearAsync(Guid destinationId, double radiusKm, int take, CancellationToken ct)
    {
        var sql = $"""
            SELECT {AttractionColumns}, ST_Distance(a.location, t.location) / 1000.0 AS distance_km
            FROM destinations.destinations t
            JOIN destinations.attractions a ON ST_DWithin(a.location, t.location, @meters)
            WHERE t.id = @id
            ORDER BY distance_km, a.rank, a.name
            LIMIT @take
            """;
        return await ReadAttractionsAsync(sql, [new("id", destinationId), new("meters", radiusKm * 1000), new("take", take)], ct).ConfigureAwait(false);
    }

    /// <summary>Catalogue places and sights within <paramref name="radiusKm"/> of a point, closest first.</summary>
    public async Task<(List<NearbyPlace> Places, List<AttractionResponse> Sights)> NearPointAsync(
        double latitude, double longitude, double radiusKm, int takePlaces, int takeSights, Guid? viewer, CancellationToken ct)
    {
        const string Point = "ST_SetSRID(ST_MakePoint(@lon, @lat), 4326)::geography";
        var parameters = new List<NpgsqlParameter> { new("lat", latitude), new("lon", longitude), new("meters", radiusKm * 1000), new("take", takePlaces) };
        var saved = viewer is null ? "false" : "EXISTS (SELECT 1 FROM destinations.saved_places s WHERE s.user_id = @viewer AND s.destination_id = d.id)";
        if (viewer is not null)
        {
            parameters.Add(new NpgsqlParameter("viewer", viewer.Value));
        }

        var placesSql = $"""
            SELECT {CardColumns}, {saved} AS is_saved, ST_Distance(d.location, {Point}) / 1000.0 AS distance_km
            FROM destinations.destinations d
            JOIN destinations.countries c ON c.code = d.country_code
            WHERE ST_DWithin(d.location, {Point}, @meters)
            ORDER BY distance_km, d.slug
            LIMIT @take
            """;
        var places = new List<NearbyPlace>();
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using (var command = Command(connection, placesSql, parameters))
        await using (var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false))
        {
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                places.Add(new NearbyPlace(ReadCard(reader), Math.Round(reader.GetDouble(reader.GetOrdinal("distance_km")), 1)));
            }
        }

        var sightsSql = $"""
            SELECT {AttractionColumns}, ST_Distance(a.location, {Point}) / 1000.0 AS distance_km
            FROM destinations.attractions a
            WHERE ST_DWithin(a.location, {Point}, @meters)
            ORDER BY distance_km, a.rank
            LIMIT @take
            """;
        var sights = await ReadAttractionsAsync(sightsSql, [new("lat", latitude), new("lon", longitude), new("meters", radiusKm * 1000), new("take", takeSights)], ct).ConfigureAwait(false);
        return (places, sights);
    }

    /// <summary>A collection's places in their saved order, each with the great-circle distance from the previous one.</summary>
    public async Task<List<RouteStop>> RouteAsync(Guid collectionId, CancellationToken ct)
    {
        const string Sql = """
            SELECT d.slug, d.name, ST_Y(d.location::geometry) AS latitude, ST_X(d.location::geometry) AS longitude,
                   ST_Distance(d.location, lag(d.location) OVER (ORDER BY i.position, i.added_at)) / 1000.0 AS leg_km
            FROM destinations.collection_items i
            JOIN destinations.destinations d ON d.id = i.destination_id
            WHERE i.collection_id = @id
            ORDER BY i.position, i.added_at
            """;
        var stops = new List<RouteStop>();
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = Command(connection, Sql, [new NpgsqlParameter("id", collectionId)]);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            stops.Add(new RouteStop(
                reader.GetString(0), reader.GetString(1), Math.Round(reader.GetDouble(2), 5), Math.Round(reader.GetDouble(3), 5),
                reader.IsDBNull(4) ? null : Math.Round(reader.GetDouble(4), 1)));
        }

        return stops;
    }

    private async Task<List<AttractionResponse>> ReadAttractionsAsync(string sql, List<NpgsqlParameter> parameters, CancellationToken ct)
    {
        var result = new List<AttractionResponse>();
        var connection = await OpenAsync(ct).ConfigureAwait(false);
        await using var command = Command(connection, sql, parameters);
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            result.Add(ReadAttraction(reader));
        }

        return result;
    }

    private static AttractionResponse ReadAttraction(DbDataReader r) => new(
        r.GetGuid(r.GetOrdinal("id")),
        r.GetString(r.GetOrdinal("name")),
        r.GetString(r.GetOrdinal("kind")),
        r.IsDBNull(r.GetOrdinal("description")) ? null : r.GetString(r.GetOrdinal("description")),
        Math.Round(r.GetDouble(r.GetOrdinal("latitude")), 5),
        Math.Round(r.GetDouble(r.GetOrdinal("longitude")), 5),
        Math.Round(r.GetDouble(r.GetOrdinal("distance_km")), 2),
        $"https://www.wikidata.org/wiki/{r.GetString(r.GetOrdinal("wikidata_id"))}");
}
