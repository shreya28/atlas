using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Persistence;
using Atlas.Modules.Destinations.Seed;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

// ---------- Search and browse ----------

internal sealed record SearchDestinationsQuery(
    string? Text,
    int? BudgetMax,
    string? Continent,
    string? Country,
    IReadOnlyList<string> Styles,
    int? Month,
    string? Sort,
    string? Cursor,
    int? Limit,
    Guid? ViewerId) : IRequest<DestinationPage>
{
    public const int DefaultLimit = 24;
    public const int MaxLimit = 60;
    public const int MaxTextLength = 100;
}

internal sealed class SearchDestinationsValidator : AbstractValidator<SearchDestinationsQuery>
{
    public SearchDestinationsValidator()
    {
        RuleFor(x => x.Text).MaximumLength(SearchDestinationsQuery.MaxTextLength).WithMessage("Keep the search under 100 characters.");
        RuleFor(x => x.BudgetMax).InclusiveBetween(1, 4).When(x => x.BudgetMax is not null).WithMessage("Budget is a tier from 1 to 4.");
        RuleFor(x => x.Continent).Must(c => c is null || CatalogueRules.Continents.Contains(c)).WithMessage("Choose a continent from the list.");
        RuleFor(x => x.Country).Matches("^[A-Z]{2}$").When(x => x.Country is not null).WithMessage("Use a two-letter country code.");
        RuleFor(x => x.Styles).Must(s => s.Count <= 5 && s.All(CatalogueRules.Styles.Contains)).WithMessage("Choose up to 5 trip styles from the list.");
        RuleFor(x => x.Month).InclusiveBetween(1, 12).When(x => x.Month is not null).WithMessage("Month is 1 to 12.");
        RuleFor(x => x.Sort).Must(s => s is null or "relevance" or "name" or "budget").WithMessage("Sort by relevance, name or budget.");
        RuleFor(x => x.Limit).InclusiveBetween(1, SearchDestinationsQuery.MaxLimit).When(x => x.Limit is not null).WithMessage("Limit is 1 to 60.");
        RuleFor(x => x.Cursor).MaximumLength(500);
    }
}

internal sealed class SearchDestinationsHandler(CatalogueSql sql) : IRequestHandler<SearchDestinationsQuery, DestinationPage>
{
    public async Task<Result<DestinationPage>> Handle(SearchDestinationsQuery request, CancellationToken cancellationToken)
    {
        var text = string.IsNullOrWhiteSpace(request.Text) ? null : request.Text.Trim();
        var folded = text is null ? null : CatalogueSeeder.Fold(text);
        if (folded is { Length: 0 })
        {
            (text, folded) = (null, null);
        }

        var filter = new CatalogueFilter(text, folded, request.BudgetMax, request.Continent, request.Country,
            [.. request.Styles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], request.Month);
        var sort = request.Sort switch
        {
            "name" => CatalogueSort.Name,
            "budget" => CatalogueSort.Budget,
            "relevance" when folded is not null => CatalogueSort.Relevance,
            null when folded is not null => CatalogueSort.Relevance,
            _ => CatalogueSort.Name, // Relevance means nothing without search text.
        };

        CatalogueCursor? after = null;
        if (request.Cursor is not null)
        {
            after = CatalogueCursor.TryDecode(request.Cursor);
            if (after is null || after.Sort != sort || after.Filter != filter.Fingerprint())
            {
                return DestinationErrors.BadCursor;
            }
        }

        var take = request.Limit ?? SearchDestinationsQuery.DefaultLimit;
        var (rows, total) = await sql.SearchAsync(filter, sort, after, take + 1, request.ViewerId, cancellationToken).ConfigureAwait(false);
        string? next = null;
        if (rows.Count > take)
        {
            rows.RemoveAt(take);
            var last = rows[^1];
            next = new CatalogueCursor(sort, filter.Fingerprint(), last.Card.Slug, last.SearchName, last.Card.BudgetLevel, last.Score).Encode();
        }

        return new DestinationPage([.. rows.Select(r => r.Card)], total, next);
    }
}

// ---------- Filter options ----------

internal sealed record GetDestinationFiltersQuery : IRequest<DestinationFilters>;

internal sealed class GetDestinationFiltersHandler(DestinationsDbContext db) : IRequestHandler<GetDestinationFiltersQuery, DestinationFilters>
{
    public async Task<Result<DestinationFilters>> Handle(GetDestinationFiltersQuery request, CancellationToken cancellationToken)
    {
        var countries = await db.Destinations.AsNoTracking()
            .GroupBy(d => new { d.CountryCode, d.Country.Name, d.Country.Continent })
            .Select(g => new CountryOption(g.Key.CountryCode, g.Key.Name, g.Key.Continent, g.Count()))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        countries = [.. countries.OrderBy(c => c.Name, StringComparer.Ordinal)];
        return new DestinationFilters(
            countries,
            [.. CatalogueRules.Continents.Where(c => countries.Any(x => x.Continent == c))],
            CatalogueRules.Styles,
            CatalogueRules.Kinds,
            countries.Sum(c => c.Places));
    }
}

// ---------- One place ----------

internal sealed record GetDestinationQuery(string Slug, Guid? ViewerId) : IRequest<DestinationDetail>;

internal sealed class GetDestinationHandler(DestinationsDbContext db, CatalogueSql sql) : IRequestHandler<GetDestinationQuery, DestinationDetail>
{
    public const int NearbyCount = 4;

    public async Task<Result<DestinationDetail>> Handle(GetDestinationQuery request, CancellationToken cancellationToken)
    {
        var slug = request.Slug.ToLowerInvariant();
        var d = await db.Destinations.AsNoTracking().Include(x => x.Country)
            .SingleOrDefaultAsync(x => x.Slug == slug, cancellationToken).ConfigureAwait(false);
        if (d is null)
        {
            return DestinationErrors.NotFound;
        }

        var saved = false;
        VisitInfo? visited = null;
        IReadOnlyList<CollectionRef> collections = [];
        if (request.ViewerId is { } viewer)
        {
            saved = await db.SavedPlaces.AnyAsync(s => s.UserId == viewer && s.DestinationId == d.Id, cancellationToken).ConfigureAwait(false);
            visited = await db.VisitedPlaces.AsNoTracking()
                .Where(v => v.UserId == viewer && v.DestinationId == d.Id)
                .Select(v => new VisitInfo(v.Year))
                .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            collections = await db.Collections.AsNoTracking()
                .Where(c => c.OwnerId == viewer && c.Items.Any(i => i.DestinationId == d.Id))
                .OrderBy(c => c.Name)
                .Select(c => new CollectionRef(c.Id, c.Name))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        var nearby = await sql.NearbyAsync(d.Id, NearbyCount, request.ViewerId, cancellationToken).ConfigureAwait(false);
        return new DestinationDetail(
            CardMapping.ToCard(d, saved),
            d.Country.Currency,
            nearby,
            collections,
            [
                new SourceNote("Location and country", "Wikidata", $"https://www.wikidata.org/wiki/{d.WikidataId}", "CC0 1.0"),
                new SourceNote("Summary, trip styles, best months and budget tier", "Atlas editors", null, null),
            ],
            visited);
    }
}

internal static class CardMapping
{
    public static DestinationCard ToCard(Destination d, bool saved) => new(
        d.Slug, d.Name, d.Kind, d.CountryCode, d.Country.Name, d.Country.Continent, d.Summary, d.BudgetLevel,
        [.. d.BestMonths.Select(m => (int)m)], d.Styles, Math.Round(d.Location.Y, 5), Math.Round(d.Location.X, 5), saved);
}
