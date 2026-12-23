using Atlas.Modules.Trips.Documents;
using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Privacy;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Features;

/// <summary>Trips in "download my data", and removed (with their private files) when the account is deleted.</summary>
internal sealed class TripsPersonalData(TripsDbContext db, DocumentStore store, IUserContacts contacts, IEnumerable<ITripDataOwner> dataOwners) : IPersonalDataContributor
{
    public string Section => "trips";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var trips = await db.VisibleTo(userId).AsNoTracking().AsSplitQuery()
            .Include(t => t.Stops).Include(t => t.Days).ThenInclude(d => d.Activities)
            .Include(t => t.Stays).Include(t => t.Transport).Include(t => t.Packing).Include(t => t.Documents.Where(d => d.UploadedBy == userId))
            .Include(t => t.Members.Where(m => m.UserId == userId))
            .OrderBy(t => t.StartDate)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var reminders = await db.Reminders.AsNoTracking().Where(r => r.UserId == userId).ToListAsync(cancellationToken).ConfigureAwait(false);

        var ideas = await db.Ideas.AsNoTracking().Where(i => i.SuggestedBy == userId).ToListAsync(cancellationToken).ConfigureAwait(false);
        var votes = await (from v in db.Votes.AsNoTracking() join i in db.Ideas on v.IdeaId equals i.Id where v.UserId == userId select new { i.TripId, i.Title, v.Value })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var messages = await db.Messages.AsNoTracking().Where(m => m.AuthorId == userId).OrderBy(m => m.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);
        var address = await AddressAsync(userId, cancellationToken).ConfigureAwait(false);
        var invitations = await db.Invitations.AsNoTracking().Where(i => i.InvitedBy == userId || i.Email == address).OrderBy(i => i.CreatedAt).ToListAsync(cancellationToken).ConfigureAwait(false);

        var shown = trips.Select(t => new
        {
            t.Title,
            Role = t.Members.Single().Role.ToString(),
            t.StartDate,
            t.EndDate,
            t.TimeZone,
            t.Currency,
            Status = t.Status.ToString(),
            t.Notes,
            t.CreatedAt,
            Places = t.Stops.OrderBy(s => s.Position).Select(s => new { s.Name, s.Country, s.DestinationSlug, s.ArriveOn, s.DepartOn }),
            Days = t.Days.OrderBy(d => d.Date).Select(d => new
            {
                d.Date,
                d.Title,
                d.Notes,
                Activities = d.Activities.OrderBy(a => a.Position)
                    .Select(a => new { a.Title, a.Kind, a.StartTime, a.EndTime, a.Place, a.EstimatedCost, a.BookingReference, a.Notes }),
            }),
            Stays = t.Stays.OrderBy(s => s.CheckIn).Select(s => new { s.Name, s.Address, s.CheckIn, s.CheckOut, s.BookingReference, s.Notes }),
            Transport = t.Transport.OrderBy(l => l.DepartLocal).Select(l => new { l.Mode, l.FromPlace, l.ToPlace, l.DepartLocal, l.ArriveLocal, l.Carrier, l.BookingReference, l.Notes }),
            Packing = t.Packing.OrderBy(p => p.Category).ThenBy(p => p.Position).Select(p => new { p.Text, p.Category, p.IsPacked }),

            // The files themselves are not inside the export file; each can be downloaded from the trip's Documents tab.
            Documents = t.Documents.OrderBy(d => d.CreatedAt).Select(d => new { d.FileName, d.Kind, d.ContentType, d.SizeBytes, d.CreatedAt }),
            Reminders = reminders.Where(r => r.TripId == t.Id).OrderBy(r => r.RemindAt).Select(r => new { r.RemindAt, r.Text, r.SentAt }),
            Votes = votes.Where(v => v.TripId == t.Id).Select(v => new { Idea = v.Title, v.Value }),
        }).ToList();

        // Listed on their own, because they stay on a trip after its writer leaves it.
        return new
        {
            Trips = shown,
            Ideas = ideas.Select(i => new { i.TripId, i.Title, i.Kind, i.Place, i.Notes, i.CreatedAt }),
            Messages = messages.Select(m => new { m.TripId, m.Text, m.CreatedAt }),
            Invitations = invitations.Select(i => new { Direction = i.InvitedBy == userId ? "sent" : "received", i.Email, Role = i.Role.ToString(), Status = i.Status.ToString(), i.CreatedAt, i.ExpiresAt }),
        };
    }

    private async Task<string?> AddressAsync(Guid userId, CancellationToken ct) =>
        await contacts.FindAsync(userId, ct).ConfigureAwait(false) is { } contact ? TripInvitation.Normalise(contact.Email) : null;

    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        var owned = await db.Trips.Where(t => t.Members.Any(m => m.UserId == userId && m.Role == TripRole.Owner)).Select(t => t.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var tripId in owned)
        {
            await store.DeleteTripAsync(tripId, cancellationToken).ConfigureAwait(false);
        }

        foreach (var owner in dataOwners)
        {
            await owner.DeleteForTripsAsync(owned, cancellationToken).ConfigureAwait(false);
        }

        await db.Trips.Where(t => owned.Contains(t.Id)).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

        // What they left in other people's trips: files, reminders, ideas, votes, messages, invitations and memberships.
        var files = await db.Documents.Where(d => d.UploadedBy == userId).Select(d => d.BlobName).ToListAsync(cancellationToken).ConfigureAwait(false);
        foreach (var name in files)
        {
            await store.DeleteAsync(name, cancellationToken).ConfigureAwait(false);
        }

        await db.Documents.Where(d => d.UploadedBy == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Reminders.Where(r => r.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Votes.Where(v => v.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Ideas.Where(i => i.SuggestedBy == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Messages.Where(m => m.AuthorId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        var address = await AddressAsync(userId, cancellationToken).ConfigureAwait(false);
        await db.Invitations.Where(i => i.InvitedBy == userId || i.Email == address).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Members.Where(m => m.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}
