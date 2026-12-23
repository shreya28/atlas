using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Atlas.AI.Contracts;
using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

/// <summary>The catalogue, for the search index: each place with its styles, best months and sights in words.</summary>
internal sealed class PlaceSearchSource(DestinationsDbContext db) : ISearchSource
{
    public const string SourceName = "place";

    private static readonly string[] Budgets = ["", "Very cheap.", "Moderate prices.", "Comfortable prices.", "Expensive."];

    // As people would say it: the model finds little in a bare label such as "wellness".
    private static readonly Dictionary<string, string> Styles = new()
    {
        ["beaches"] = "beaches by the sea",
        ["mountains"] = "mountains and hiking",
        ["nature"] = "nature and the outdoors",
        ["food"] = "good food",
        ["culture"] = "culture and history",
        ["cities"] = "city life",
        ["nightlife"] = "nightlife",
        ["wellness"] = "quiet, rest and wellness",
        ["adventure"] = "adventure and outdoor sports",
        ["road-trips"] = "road trips",
    };

    public string Name => SourceName;

    // The stamp is made of the text itself, so new sights count as a change of the place.
    public async Task<IReadOnlyList<SearchStamp>> StampsAsync(Guid? after, int take, CancellationToken cancellationToken)
    {
        var ids = await db.Destinations.Where(d => after == null || d.Id.CompareTo(after.Value) > 0).OrderBy(d => d.Id).Take(take).Select(d => d.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        var stamps = (await LoadAsync(ids, cancellationToken).ConfigureAwait(false)).ToDictionary(d => d.Id, d => d.Stamp);
        return [.. ids.Where(stamps.ContainsKey).Select(id => new SearchStamp(id, stamps[id]))];
    }

    public async Task<IReadOnlyList<SearchDocument>> LoadAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var places = await db.Destinations.AsNoTracking().Include(d => d.Country).Where(d => ids.Contains(d.Id)).ToListAsync(cancellationToken).ConfigureAwait(false);
        var sights = (await db.Attractions.AsNoTracking().Where(a => ids.Contains(a.DestinationId)).OrderBy(a => a.Name).ThenBy(a => a.Id)
            .Select(a => new { a.DestinationId, a.Name, a.Description }).ToListAsync(cancellationToken).ConfigureAwait(false)).ToLookup(a => a.DestinationId);
        return [.. places.Select(d =>
        {
            var months = string.Join(", ", d.BestMonths.Select(m => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m)));
            var context = $"{d.Kind} in {d.Country.Name}, {d.Country.Continent}. For {string.Join(", ", d.Styles.Select(s => Styles.GetValueOrDefault(s, s)))}. Best in {months}. {Budgets.ElementAtOrDefault(d.BudgetLevel)}".TrimEnd();
            var text = new StringBuilder(d.Summary);
            if (sights[d.Id].Any())
            {
                text.Append("\n# Sights\n"); // A passage of their own: a long list of names would drown what the place is like.
            }

            foreach (var sight in sights[d.Id])
            {
                text.Append(sight.Name).Append(sight.Description is { Length: > 0 } what ? $": {what}. " : ". ");
            }

            var stamp = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{d.Name}\n{context}\n{text}")), 0, 16);
            return new SearchDocument(d.Id, null, stamp, d.Name, context, text.ToString().Trim());
        })];
    }
}

/// <summary>Places that fit a description, for when no name or word matches exactly: "somewhere quiet by the sea".</summary>
internal sealed record SuggestPlacesQuery(string? Text, Guid? ViewerId) : IRequest<PlaceSuggestions>;

internal sealed class SuggestPlacesValidator : AbstractValidator<SuggestPlacesQuery>
{
    public SuggestPlacesValidator() =>
        RuleFor(x => x.Text).NotEmpty().WithMessage("Say what you are looking for.")
            .MaximumLength(SearchDestinationsQuery.MaxTextLength).WithMessage("Keep the search under 100 characters.");
}

internal sealed class SuggestPlacesHandler(ISearchIndex index, CatalogueSql sql) : IRequestHandler<SuggestPlacesQuery, PlaceSuggestions>
{
    private const int Count = 6;

    public async Task<Result<PlaceSuggestions>> Handle(SuggestPlacesQuery request, CancellationToken cancellationToken)
    {
        var found = await index.SearchAsync(new(request.Text!, [PlaceSearchSource.SourceName], null, Count, Loose: true), cancellationToken).ConfigureAwait(false);
        var cards = await sql.CardsAsync([.. found.Hits.Select(h => h.Id)], request.ViewerId, cancellationToken).ConfigureAwait(false);
        return new PlaceSuggestions([.. found.Hits.Where(h => cards.ContainsKey(h.Id)).Select(h => cards[h.Id])], found.ByMeaning);
    }
}
