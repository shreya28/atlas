using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using Atlas.Infrastructure.Http;
using Atlas.Modules.Trips.Documents;
using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Features;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Email;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Trips.Sharing;

internal sealed class TripAudience(TripsDbContext db) : ITripAudience
{
    public async Task<IReadOnlyList<Guid>> MembersAsync(Guid tripId, CancellationToken cancellationToken) =>
        await db.Members.AsNoTracking().Where(m => m.TripId == tripId).Select(m => m.UserId).ToListAsync(cancellationToken).ConfigureAwait(false);
}

internal sealed class TripDirectory(TripsDbContext db) : ITripDirectory
{
    public async Task<TripFacts?> FindAsync(Guid tripId, Guid userId, CancellationToken cancellationToken) =>
        (await ReadAsync(db.VisibleTo(userId).Where(t => t.Id == tripId), userId, cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    public Task<IReadOnlyList<TripFacts>> ListAsync(Guid userId, CancellationToken cancellationToken) => ReadAsync(db.VisibleTo(userId), userId, cancellationToken);

    public async Task<IReadOnlyList<TripStart>> StartingAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        var rows = await db.Trips.AsNoTracking().Where(t => t.StartDate >= from && t.StartDate <= to && t.Status != TripStatus.Cancelled)
            .Select(t => new
            {
                t.Id, t.Title, t.StartDate, t.EndDate,
                Members = t.Members.Select(m => m.UserId).ToList(),
                First = t.Stops.Where(s => s.DestinationSlug != null).OrderBy(s => s.Position).Select(s => s.DestinationSlug).FirstOrDefault(),
            }).ToListAsync(cancellationToken).ConfigureAwait(false);
        return [.. rows.Select(t => new TripStart(t.Id, t.Title, t.StartDate, t.EndDate, t.Members, t.First))];
    }

    private static async Task<IReadOnlyList<TripFacts>> ReadAsync(IQueryable<Trip> trips, Guid userId, CancellationToken ct)
    {
        var rows = await trips.AsNoTracking().Select(t => new { t.Id, t.Title, t.Currency, t.StartDate, t.EndDate, Members = t.Members.Select(m => new { m.UserId, m.Role }).ToList() })
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.Select(t =>
        {
            var role = t.Members.Single(m => m.UserId == userId).Role;
            return new TripFacts(t.Id, t.Title, t.Currency, t.StartDate, t.EndDate, role == TripRole.Owner, role != TripRole.Viewer, [.. t.Members.Select(m => m.UserId)]);
        })];
    }
}

/// <summary>What part of a trip changed. The web app refreshes only that part.</summary>
internal static class TripAreas
{
    public const string ChangedEvent = "tripChanged";
    public const string All = "all";

    public static string Of(string path, Guid tripId)
    {
        var id = tripId.ToString();
        var at = path.IndexOf(id, StringComparison.OrdinalIgnoreCase);
        var rest = at < 0 ? string.Empty : path[(at + id.Length)..].Trim('/');
        if (rest.StartsWith("ideas/", StringComparison.OrdinalIgnoreCase) && rest.EndsWith("/plan", StringComparison.OrdinalIgnoreCase))
        {
            return All; // The idea and the day both changed.
        }

        return rest.Split('/')[0].ToLowerInvariant() switch
        {
            "documents" => "documents",
            "packing" => "packing",
            "reminders" => "reminders",
            "ideas" => "ideas",
            "messages" => "messages",
            "members" or "invitations" => "members",
            _ => "trip",
        };
    }
}

/// <summary>
/// After any successful write under <c>/trips/{id}</c>, tells the members' open tabs which part changed. It sits on the
/// whole route group, so a new endpoint cannot forget to do it.
/// </summary>
internal sealed class TripChangeFilter(ILiveUpdates live) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var http = context.HttpContext;
        if (HttpMethods.IsGet(http.Request.Method) || !Guid.TryParse(http.GetRouteValue("id") as string, out var tripId))
        {
            return await next(context).ConfigureAwait(false);
        }

        // Read before the change: afterwards a deleted trip has no members, and someone just removed must still hear it.
        var audience = http.RequestServices.GetRequiredService<ITripAudience>();
        var members = await audience.MembersAsync(tripId, http.RequestAborted).ConfigureAwait(false);
        var actor = http.User.GetUserId();
        var result = await next(context).ConfigureAwait(false);

        // Deletes answer 204 even when there was nothing to delete, so a stranger's request must not reach the members.
        if (members.Contains(actor) && result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 })
        {
            var area = TripAreas.Of(http.Request.Path, tripId);
            if (area is "trip" or "members" && HttpMethods.IsDelete(http.Request.Method)
                && !(await audience.MembersAsync(tripId, http.RequestAborted).ConfigureAwait(false)).Contains(actor))
            {
                // They deleted the trip or left it. Their own page is moving on; a refresh would only find nothing.
                members = [.. members.Where(m => m != actor)];
            }

            await live.SendAsync(area == "reminders" ? [actor] : members, TripAreas.ChangedEvent, new { tripId, area }).ConfigureAwait(false);
        }

        return result;
    }
}

internal static class SharingErrors
{
    public static readonly Error OwnerOnly = new("trips.owner_only", "Only the person who made this trip can do that.", ErrorKind.Forbidden);

    public static readonly Error InvitationNotFound = Error.NotFound("trips.invitation_not_found", "There is no open invitation here for your account. It may have expired, been withdrawn, or been sent to a different email address.");

    public static readonly Error Full = Error.Conflict("trips.full", $"A trip can have up to {TripInvitation.MaxPeople} people, counting open invitations.");

    public static readonly Error AlreadyInvited = Error.Conflict("trips.already_invited", "That address already has an open invitation to this trip.");

    public static readonly Error Declined = Error.Conflict("trips.invitation_declined", "They declined an invitation to this trip. Ask them first, outside Atlas.");

    public static readonly Error TooManyInvitations = Error.Conflict("trips.invitations_limit", $"You can send up to {TripInvitation.MaxPerDay} invitations a day. Try again tomorrow.");

    public static readonly Error OwnerStays = Error.Conflict("trips.owner_stays", "The owner can’t leave their own trip. Delete the trip instead.");

    public static readonly Error MemberNotFound = Error.NotFound("trips.member_not_found", "That person is not on this trip.");

    public static readonly Error IdeasFull = Error.Conflict("trips.ideas_full", $"A trip can hold up to {TripIdea.MaxPerTrip} ideas. Delete some to add more.");

    public static readonly Error IdeaPlanned = Error.Conflict("trips.idea_planned", "That idea is already on the plan.");

    public static readonly Error MessagesFull = Error.Conflict("trips.messages_full", "This chat is full. Delete old messages to write new ones.");

    public static readonly Error SlowDown = Error.Conflict("trips.slow_down", "You’re writing very fast. Wait a minute, then try again.");

    /// <summary>Members learn that they may not; everyone else learns nothing.</summary>
    public static async Task<Error?> RequireOwnerAsync(TripsDbContext db, Guid userId, Guid tripId, CancellationToken ct)
    {
        var role = await db.Members.Where(m => m.TripId == tripId && m.UserId == userId).Select(m => (TripRole?)m.Role)
            .SingleOrDefaultAsync(ct).ConfigureAwait(false);
        return role switch { null => TripErrors.NotFound, TripRole.Owner => null, _ => OwnerOnly };
    }
}

/// <summary>Takes a person off a trip with everything on it that is only theirs: the files they added and their reminders.</summary>
internal sealed class MemberRemoval(TripsDbContext db, DocumentStore store)
{
    public async Task RemoveAsync(Guid tripId, Guid userId, CancellationToken ct)
    {
        // Access ends first. If deleting a file then fails, the file is still theirs alone and goes with their account or the trip.
        await db.Members.Where(m => m.TripId == tripId && m.UserId == userId && m.Role != TripRole.Owner).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        await db.Reminders.Where(r => r.TripId == tripId && r.UserId == userId).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        var files = await db.Documents.Where(d => d.TripId == tripId && d.UploadedBy == userId).Select(d => new { d.Id, d.BlobName }).ToListAsync(ct).ConfigureAwait(false);
        foreach (var file in files)
        {
            await store.DeleteAsync(file.BlobName, ct).ConfigureAwait(false);
            await db.Documents.Where(d => d.Id == file.Id).ExecuteDeleteAsync(ct).ConfigureAwait(false);
        }
    }
}

/// <summary>Deletes invitations past their keep date, whatever became of them. Run by the reminder worker on every tick.</summary>
internal sealed class InvitationRetention(TripsDbContext db, IClock clock)
{
    public Task<int> PurgeAsync(CancellationToken ct)
    {
        var oldest = clock.UtcNow.AddDays(-TripInvitation.KeepDays);
        return db.Invitations.Where(i => i.CreatedAt < oldest).ExecuteDeleteAsync(ct);
    }
}

internal sealed class InvitationEmails(IEmailSender email, IConfiguration configuration)
{
    public ValueTask SendAsync(TripInvitation invitation, string inviter, Trip trip, CancellationToken ct)
    {
        var name = Inert(inviter);
        var title = Inert(trip.Title);
        var starts = trip.StartDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var link = $"{(configuration["App:PublicUrl"] ?? string.Empty).TrimEnd('/')}/invitations/{invitation.Id}";
        var can = invitation.Role == TripRole.Editor ? "see and edit the plan" : "see the plan, suggest ideas, vote and chat";
        var expires = invitation.ExpiresAt.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var text = $"Hello,\n\n{name} invited you to a trip on Atlas: {title} (starts {starts}). You could {can}.\n\nSee the invitation: {link}\n\nSign in with this email address, or create an account with it. The invitation ends on {expires}.\n\nIf you don't know {name}, ignore this email. Nothing happens unless you accept.\n\nAtlas";

        var h = HtmlEncoder.Default;
        var html = $"""
            <!doctype html><html><body style="margin:0;background:#f6f2e8;font-family:Georgia,serif;color:#22261f">
            <div style="max-width:520px;margin:0 auto;padding:40px 24px">
            <p style="font-size:22px;margin:0 0 24px">Atlas</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">{h.Encode(name)} invited you to a trip:</p>
            <p style="font-size:20px;line-height:1.4">{h.Encode(title)}</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">It starts on {h.Encode(starts)}. You could {h.Encode(can)}.</p>
            <p style="margin:28px 0"><a href="{h.Encode(link)}" style="display:inline-block;background:#1e4a38;color:#f6f2e8;text-decoration:none;padding:12px 20px;border-radius:6px;font-family:Arial,sans-serif;font-size:15px">See the invitation</a></p>
            <p style="font-family:Arial,sans-serif;font-size:14px;line-height:1.6">Sign in with this email address, or create an account with it. The invitation ends on {h.Encode(expires)}.</p>
            <p style="font-family:Arial,sans-serif;font-size:13px;line-height:1.6;color:#5c5448">If you don’t know {h.Encode(name)}, ignore this email. Nothing happens unless you accept.</p>
            </div></body></html>
            """;
        return email.SendAsync(new EmailMessage(invitation.Email, $"{name} invited you to a trip on Atlas", text, html), ct);
    }

    /// <summary>
    /// Names and titles are typed by people and this email goes to someone who did not ask for it. Mail apps turn
    /// anything like an address into a link, so the characters that make one are taken out.
    /// </summary>
    internal static string Inert(string value)
    {
        var result = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            result.Append(char.IsControl(c) || c is '.' or '/' or ':' or '@' or '\\' ? ' ' : c);
        }

        return string.Join(' ', result.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
