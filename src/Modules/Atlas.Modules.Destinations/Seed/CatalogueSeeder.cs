using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite.Geometries;

namespace Atlas.Modules.Destinations.Seed;

/// <summary>
/// Loads the curated catalogue that ships inside this assembly and upserts it by slug. Safe to run on
/// every deployment. It never deletes: a place dropped from the files stays until removed by hand,
/// because people may have saved it.
/// </summary>
public sealed class CatalogueSeeder(DestinationsDbContext db, IClock clock)
{
    private static readonly GeometryFactory Geography = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<int> SeedAsync(CancellationToken cancellationToken = default)
    {
        var (editorial, facts) = Load();
        var continents = editorial.Continents;

        var countries = await db.Countries.ToDictionaryAsync(c => c.Code, cancellationToken).ConfigureAwait(false);
        foreach (var fact in facts.Countries)
        {
            if (!countries.TryGetValue(fact.Code, out var country))
            {
                country = new Country { Code = fact.Code, Name = fact.Name, Continent = continents[fact.Code], WikidataId = fact.Qid };
                db.Countries.Add(country);
                countries[fact.Code] = country;
            }

            country.Name = fact.Name;
            country.Continent = continents[fact.Code];
            country.Currency = fact.Currency;
            country.WikidataId = fact.Qid;
        }

        var existing = await db.Destinations.ToDictionaryAsync(d => d.Slug, cancellationToken).ConfigureAwait(false);
        var factsBySlug = facts.Destinations.ToDictionary(f => f.Slug, StringComparer.Ordinal);
        var now = clock.UtcNow;
        foreach (var entry in editorial.Destinations)
        {
            if (!factsBySlug.TryGetValue(entry.Slug, out var fact))
            {
                throw new InvalidOperationException($"No Wikidata facts for '{entry.Slug}'. Run tools/seed/fetch-wikidata.mjs.");
            }

            var country = countries[entry.Country];
            if (!existing.TryGetValue(entry.Slug, out var destination))
            {
                destination = new Destination
                {
                    Id = StableId(entry.Slug),
                    Slug = entry.Slug,
                    Name = entry.Name,
                    Kind = entry.Kind,
                    CountryCode = entry.Country,
                    Location = Point(fact),
                    Summary = entry.Summary,
                    WikidataId = fact.Qid,
                    SearchName = Fold(entry.Name),
                    SearchKeywords = string.Empty,
                };
                db.Destinations.Add(destination);
            }

            destination.Name = entry.Name;
            destination.Kind = entry.Kind;
            destination.CountryCode = entry.Country;
            destination.Location = Point(fact);
            destination.Summary = entry.Summary;
            destination.BestMonths = [.. entry.Months.Order().Select(m => (short)m)];
            destination.BudgetLevel = (short)entry.Budget;
            destination.Styles = [.. entry.Styles.Order(StringComparer.Ordinal)];
            destination.WikidataId = fact.Qid;
            destination.SearchName = Fold(entry.Name);
            destination.SearchKeywords = Fold($"{country.Name} {country.Continent} {entry.Kind}");
            if (db.Entry(destination).State != EntityState.Unchanged)
            {
                destination.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return editorial.Destinations.Count;
    }

    /// <summary>Lower-case, accents removed: "Reykjavík" → "reykjavik", "Hội An" → "hoi an".</summary>
    public static string Fold(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(c switch { 'đ' or 'Đ' => 'd', 'ø' or 'Ø' => 'o', 'ł' or 'Ł' => 'l', _ => c });
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC).ToLowerInvariant().Trim();
    }

    /// <summary>The same slug gets the same id in every environment, so links and test fixtures stay stable.</summary>
    internal static Guid StableId(string slug)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes("atlas:destination:" + slug));
        var bytes = hash.AsSpan(0, 16).ToArray();
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x80); // version 8 (custom), little-endian layout of Guid
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80); // RFC 9562 variant
        return new Guid(bytes);
    }

    private static Point Point(DestinationFacts fact) => Geography.CreatePoint(new Coordinate(fact.Longitude, fact.Latitude));

    internal static (EditorialFile Editorial, FactsFile Facts) Load()
    {
        var assembly = typeof(CatalogueSeeder).Assembly;
        return (Read<EditorialFile>(assembly, "catalogue.editorial.json"), Read<FactsFile>(assembly, "catalogue.wikidata.json"));
    }

    private static T Read<T>(Assembly assembly, string name)
    {
        using var stream = assembly.GetManifestResourceStream(name) ?? throw new InvalidOperationException($"Missing embedded resource {name}.");
        return JsonSerializer.Deserialize<T>(stream, Json) ?? throw new InvalidOperationException($"{name} is empty.");
    }

    internal sealed record EditorialFile(Dictionary<string, string> Continents, List<EditorialEntry> Destinations);

    internal sealed record EditorialEntry(string Slug, string Name, string Country, string Kind, int Budget, List<int> Months, List<string> Styles, string Summary);

    internal sealed record FactsFile(string Licence, List<CountryFacts> Countries, List<DestinationFacts> Destinations);

    internal sealed record CountryFacts(string Code, string Qid, string Name, string? Currency);

    internal sealed record DestinationFacts(string Slug, string Qid, double Latitude, double Longitude);
}
