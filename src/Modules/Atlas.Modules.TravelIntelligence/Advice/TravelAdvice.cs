using System.Text.Json;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.TravelIntelligence.Advice;

/// <summary>A link to official advice. <see cref="UpdatedAt"/> is when the government last changed it, where it says so.</summary>
public sealed record AdviceLink(string Source, string WrittenFor, string Url, DateTimeOffset? UpdatedAt);

/// <summary>Links to what governments say about a country. Atlas makes no safety claims of its own and doesn't sum theirs up.</summary>
internal sealed class TravelAdvice(IntelligenceDbContext db)
{
    public const string UkIndex = "https://www.gov.uk/foreign-travel-advice";
    public const string IndiaIndex = "https://www.mea.gov.in/travel-advisories";

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<AdviceLink>>> FindAsync(IEnumerable<string> countries, CancellationToken ct)
    {
        var names = countries.Distinct(StringComparer.Ordinal).ToList();
        var keys = names.Select(Key).ToList();
        var pages = await db.AdvicePages.AsNoTracking().Where(a => keys.Contains(a.CountryKey)).ToDictionaryAsync(a => a.CountryKey, ct).ConfigureAwait(false);
        return names.ToDictionary(n => n, n =>
        {
            var links = new List<AdviceLink>();
            // A government advises on other countries, not on its own.
            if (n != "India")
            {
                links.Add(new("Ministry of External Affairs, India", "Indian citizens", IndiaIndex, null));
            }

            if (n != "United Kingdom")
            {
                var page = pages.GetValueOrDefault(Key(n));
                links.Add(new("UK Foreign, Commonwealth & Development Office", "British nationals", page is null ? UkIndex : $"https://www.gov.uk{page.Path}", page?.UpdatedAt));
            }

            return (IReadOnlyList<AdviceLink>)links;
        });
    }

    public static string Key(string country) => country.Trim().ToLowerInvariant();
}

/// <summary>Reads GOV.UK's public list of countries (Open Government Licence v3.0) once a day: which page, and when it changed.</summary>
internal sealed class GovUkFeed(HttpClient http, IntelligenceDbContext db, IClock clock)
{
    public static readonly Uri Home = new("https://www.gov.uk/");
    public static readonly TimeSpan Every = TimeSpan.FromHours(20);
    private const string Prefix = "/foreign-travel-advice/";

    /// <summary>The list has over 200 countries. A much shorter one is a mistake and must not replace a good one.</summary>
    private const int Fewest = 100;

    public async Task<int> UpdateAsync(CancellationToken ct)
    {
        var now = clock.UtcNow;
        if (await db.AdvicePages.MaxAsync(a => (DateTimeOffset?)a.CheckedAt, ct).ConfigureAwait(false) is { } last && now - last < Every)
        {
            return 0;
        }

        var pages = Parse(await http.GetStringAsync(new Uri("api/content/foreign-travel-advice", UriKind.Relative), ct).ConfigureAwait(false), now);
        if (pages.Select(p => p.Path).Distinct().Count() < Fewest)
        {
            throw new FormatException("The list of travel advice is too short to be whole.");
        }

        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(ct).ConfigureAwait(false);
            // Two instances may do this at once; the second waits and then replaces the same list.
            await db.Database.ExecuteSqlAsync($"LOCK TABLE intelligence.advice_pages IN SHARE ROW EXCLUSIVE MODE", ct).ConfigureAwait(false);
            await db.AdvicePages.ExecuteDeleteAsync(ct).ConfigureAwait(false);
            db.AdvicePages.AddRange(pages);
            await db.SaveChangesAsync(ct).ConfigureAwait(false);
            await transaction.CommitAsync(ct).ConfigureAwait(false);
        }).ConfigureAwait(false);
        return pages.Count;
    }

    internal static IReadOnlyList<AdvicePage> Parse(string json, DateTimeOffset now)
    {
        using var document = JsonDocument.Parse(json);
        var pages = new Dictionary<string, AdvicePage>(StringComparer.Ordinal);
        var others = new List<AdvicePage>();
        try
        {
            foreach (var page in document.RootElement.GetProperty("links").GetProperty("children").EnumerateArray())
            {
                var path = page.GetProperty("base_path").GetString()!;
                if (!path.StartsWith(Prefix, StringComparison.Ordinal) || path.Length > 200 || (page.TryGetProperty("withdrawn", out var withdrawn) && withdrawn.ValueKind == JsonValueKind.True))
                {
                    continue;
                }

                var country = page.GetProperty("details").GetProperty("country");
                var updated = page.GetProperty("public_updated_at").GetDateTimeOffset().ToUniversalTime();
                AdvicePage Under(string name) => new() { CountryKey = TravelAdvice.Key(name), Path = path, UpdatedAt = updated, CheckedAt = now };
                var main = Under(country.GetProperty("name").GetString()!);
                pages[main.CountryKey] = main;
                if (country.TryGetProperty("synonyms", out var synonyms))
                {
                    others.AddRange(synonyms.EnumerateArray().Select(s => Under(s.GetString()!)));
                }
            }
        }
        catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or NullReferenceException)
        {
            throw new FormatException("The list of travel advice doesn’t look the way it should.", ex);
        }

        // A country's own name goes before somebody else's other name.
        foreach (var other in others.Where(o => o.CountryKey.Length <= 100))
        {
            pages.TryAdd(other.CountryKey, other);
        }

        return [.. pages.Values];
    }
}
