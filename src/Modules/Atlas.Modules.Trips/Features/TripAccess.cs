using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

/// <summary>
/// Every trip query starts here, so access is part of the query itself (never fetch-then-check). A person reaches a
/// trip only through their membership row; editing also needs a role other than Viewer.
/// </summary>
internal static class TripAccess
{
    public static IQueryable<Trip> VisibleTo(this TripsDbContext db, Guid userId) =>
        db.Trips.Where(t => t.Members.Any(m => m.UserId == userId));

    public static IQueryable<Trip> EditableBy(this TripsDbContext db, Guid userId) =>
        db.Trips.Where(t => t.Members.Any(m => m.UserId == userId && m.Role != TripRole.Viewer));

    public static Task<bool> CanEditAsync(this TripsDbContext db, Guid userId, Guid tripId, CancellationToken ct) =>
        db.EditableBy(userId).AnyAsync(t => t.Id == tripId, ct);

    /// <summary>The trip's dates, for checks on its children; null when the person cannot edit it.</summary>
    public static Task<TripWindow?> EditableWindowAsync(this TripsDbContext db, Guid userId, Guid tripId, CancellationToken ct) =>
        db.EditableBy(userId).Where(t => t.Id == tripId)
            .Select(t => new TripWindow(t.Id, t.StartDate, t.EndDate))
            .SingleOrDefaultAsync(ct);
}

internal sealed record TripWindow(Guid Id, DateOnly Start, DateOnly End)
{
    public bool Contains(DateOnly date) => date >= Start && date <= End;
}
