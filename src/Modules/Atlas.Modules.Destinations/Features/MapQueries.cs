using Atlas.Modules.Destinations.Domain;
using Atlas.Modules.Destinations.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Destinations.Features;

// ---------- Places on the map ----------

internal sealed record MapPlacesQuery(int? BudgetMax, string? Continent, string? Country, IReadOnlyList<string> Styles, int? Month) : IRequest<MapPlaces>;

internal sealed class MapPlacesValidator : AbstractValidator<MapPlacesQuery>
{
    public MapPlacesValidator()
    {
        RuleFor(x => x.BudgetMax).InclusiveBetween(1, 4).When(x => x.BudgetMax is not null).WithMessage("Budget is a tier from 1 to 4.");
        RuleFor(x => x.Continent).Must(c => c is null || CatalogueRules.Continents.Contains(c)).WithMessage("Choose a continent from the list.");
        RuleFor(x => x.Country).Matches("^[A-Z]{2}$").When(x => x.Country is not null).WithMessage("Use a two-letter country code.");
        RuleFor(x => x.Styles).Must(s => s.Count <= 5 && s.All(CatalogueRules.Styles.Contains)).WithMessage("Choose up to 5 trip styles from the list.");
        RuleFor(x => x.Month).InclusiveBetween(1, 12).When(x => x.Month is not null).WithMessage("Month is 1 to 12.");
    }
}

internal sealed class MapPlacesHandler(CatalogueSql sql) : IRequestHandler<MapPlacesQuery, MapPlaces>
{
    public async Task<Result<MapPlaces>> Handle(MapPlacesQuery request, CancellationToken cancellationToken)
    {
        var filter = new CatalogueFilter(null, null, request.BudgetMax, request.Continent, request.Country,
            [.. request.Styles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)], request.Month);
        var places = await sql.MapPlacesAsync(filter, cancellationToken).ConfigureAwait(false);
        return new MapPlaces(places, places.Count);
    }
}

// ---------- Sights near a place ----------

internal sealed record AttractionsNearPlaceQuery(string Slug, double? RadiusKm) : IRequest<AttractionList>
{
    public const double DefaultRadiusKm = 25;
    public const double MaxRadiusKm = 50;
    public const int Take = 50;
}

internal sealed class AttractionsNearPlaceValidator : AbstractValidator<AttractionsNearPlaceQuery>
{
    public AttractionsNearPlaceValidator() =>
        RuleFor(x => x.RadiusKm).InclusiveBetween(0.1, AttractionsNearPlaceQuery.MaxRadiusKm).When(x => x.RadiusKm is not null)
            .WithMessage("Radius is 0.1 to 50 km.");
}

internal sealed class AttractionsNearPlaceHandler(DestinationsDbContext db, CatalogueSql sql) : IRequestHandler<AttractionsNearPlaceQuery, AttractionList>
{
    public async Task<Result<AttractionList>> Handle(AttractionsNearPlaceQuery request, CancellationToken cancellationToken)
    {
        var id = await Lookup.DestinationIdAsync(db, request.Slug, cancellationToken).ConfigureAwait(false);
        if (id is null)
        {
            return DestinationErrors.NotFound;
        }

        var radius = request.RadiusKm ?? AttractionsNearPlaceQuery.DefaultRadiusKm;
        var sights = await sql.AttractionsNearAsync(id.Value, radius, AttractionsNearPlaceQuery.Take, cancellationToken).ConfigureAwait(false);
        return new AttractionList(sights, radius, MapSources.Sights);
    }
}

// ---------- What is near a point ----------

internal sealed record NearPointQuery(double? Latitude, double? Longitude, double? RadiusKm, Guid? ViewerId) : IRequest<NearPoint>
{
    public const double DefaultRadiusKm = 100;
    public const double MaxRadiusKm = 500;
}

internal sealed class NearPointValidator : AbstractValidator<NearPointQuery>
{
    public NearPointValidator()
    {
        RuleFor(x => x.Latitude).NotNull().InclusiveBetween(-90, 90).WithMessage("Latitude is -90 to 90.");
        RuleFor(x => x.Longitude).NotNull().InclusiveBetween(-180, 180).WithMessage("Longitude is -180 to 180.");
        RuleFor(x => x.RadiusKm).InclusiveBetween(1, NearPointQuery.MaxRadiusKm).When(x => x.RadiusKm is not null).WithMessage("Radius is 1 to 500 km.");
    }
}

internal sealed class NearPointHandler(CatalogueSql sql) : IRequestHandler<NearPointQuery, NearPoint>
{
    public async Task<Result<NearPoint>> Handle(NearPointQuery request, CancellationToken cancellationToken)
    {
        var radius = request.RadiusKm ?? NearPointQuery.DefaultRadiusKm;
        var (places, sights) = await sql.NearPointAsync(request.Latitude!.Value, request.Longitude!.Value, radius, 20, 30, request.ViewerId, cancellationToken)
            .ConfigureAwait(false);
        return new NearPoint(places, sights, radius);
    }
}

// ---------- A collection as a route ----------

internal sealed record CollectionRouteQuery(Guid UserId, Guid CollectionId) : IRequest<CollectionRoute>;

internal sealed class CollectionRouteHandler(DestinationsDbContext db, CatalogueSql sql) : IRequestHandler<CollectionRouteQuery, CollectionRoute>
{
    public async Task<Result<CollectionRoute>> Handle(CollectionRouteQuery request, CancellationToken cancellationToken)
    {
        var name = await db.Collections.AsNoTracking()
            .Where(c => c.Id == request.CollectionId && c.OwnerId == request.UserId)
            .Select(c => c.Name)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (name is null)
        {
            return DestinationErrors.CollectionNotFound;
        }

        var stops = await sql.RouteAsync(request.CollectionId, cancellationToken).ConfigureAwait(false);
        return new CollectionRoute(request.CollectionId, name, stops, Math.Round(stops.Sum(s => s.LegKm ?? 0), 1));
    }
}

internal static class MapSources
{
    public static readonly SourceNote Sights = new("Sights: names, descriptions and locations", "Wikidata", "https://www.wikidata.org", "CC0 1.0");
}
