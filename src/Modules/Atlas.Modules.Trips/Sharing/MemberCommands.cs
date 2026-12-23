using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Features;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Trips.Sharing;

public sealed record InviteRequest(string Email, string Role);

public sealed record RoleRequest(string Role);

public sealed record MemberResponse(Guid UserId, string Name, string Role, DateTimeOffset JoinedAt, bool IsYou);

public sealed record SentInvitationResponse(Guid Id, string Email, string Role, string Status, DateTimeOffset ExpiresAt);

/// <summary>Invitations carry email addresses, so only the owner, who typed them, gets them back.</summary>
public sealed record PeopleResponse(IReadOnlyList<MemberResponse> Members, IReadOnlyList<SentInvitationResponse> Invitations);

public sealed record ReceivedInvitationResponse(Guid Id, string TripTitle, DateOnly StartDate, DateOnly EndDate, string InvitedBy, string Role, DateTimeOffset ExpiresAt);

internal static class SharedNames
{
    public const string Unknown = "Someone";

    public static string Of(this IReadOnlyDictionary<Guid, string> names, Guid id) => names.GetValueOrDefault(id) ?? Unknown;
}

// ---- People on a trip ----

internal sealed record ListPeopleQuery(Guid UserId, Guid TripId) : IRequest<PeopleResponse>;

internal sealed class ListPeopleHandler(TripsDbContext db, IPeople people, IClock clock) : IRequestHandler<ListPeopleQuery, PeopleResponse>
{
    public async Task<Result<PeopleResponse>> Handle(ListPeopleQuery request, CancellationToken cancellationToken)
    {
        var members = await db.Members.AsNoTracking()
            .Where(m => m.TripId == request.TripId && db.VisibleTo(request.UserId).Any(t => t.Id == m.TripId))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        if (members.Count == 0)
        {
            return TripErrors.NotFound;
        }

        var names = await people.NamesAsync([.. members.Select(m => m.UserId)], cancellationToken).ConfigureAwait(false);
        List<SentInvitationResponse> invitations = [];
        if (members.Any(m => m.UserId == request.UserId && m.Role == TripRole.Owner))
        {
            var now = clock.UtcNow;
            invitations = await db.Invitations.AsNoTracking()
                .Where(i => i.TripId == request.TripId && (i.Status == InvitationStatus.Pending || i.Status == InvitationStatus.Declined))
                .OrderBy(i => i.CreatedAt)
                .Select(i => new SentInvitationResponse(i.Id, i.Email, i.Role.ToString(), i.Status == InvitationStatus.Pending && i.ExpiresAt <= now ? "Expired" : i.Status.ToString(), i.ExpiresAt))
                .ToListAsync(cancellationToken).ConfigureAwait(false);
        }

        return new PeopleResponse(
            [.. members.OrderBy(m => m.Role).ThenBy(m => m.JoinedAt).Select(m => new MemberResponse(m.UserId, names.Of(m.UserId), m.Role.ToString(), m.JoinedAt, m.UserId == request.UserId))],
            invitations);
    }
}

internal sealed record ChangeRoleCommand(Guid UserId, Guid TripId, Guid MemberId, string Role) : IRequest<Unit>;

internal static class RoleRules
{
    public static IRuleBuilderOptions<T, string> MustBeGrantable<T>(this IRuleBuilder<T, string> rule) =>
        rule.Must(r => r is nameof(TripRole.Editor) or nameof(TripRole.Viewer)).WithMessage("Choose Editor or Viewer.").OverridePropertyName("role");
}

internal sealed class ChangeRoleValidator : AbstractValidator<ChangeRoleCommand>
{
    public ChangeRoleValidator() => RuleFor(x => x.Role).MustBeGrantable();
}

internal sealed class ChangeRoleHandler(TripsDbContext db, INotifier notifier) : IRequestHandler<ChangeRoleCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ChangeRoleCommand request, CancellationToken cancellationToken)
    {
        if (await SharingErrors.RequireOwnerAsync(db, request.UserId, request.TripId, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        // The owner's own row is never changed here, so a trip always keeps its owner.
        var role = Enum.Parse<TripRole>(request.Role);
        var changed = await db.Members.Where(m => m.TripId == request.TripId && m.UserId == request.MemberId && m.Role != TripRole.Owner)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Role, role), cancellationToken).ConfigureAwait(false);
        if (changed == 0)
        {
            return SharingErrors.MemberNotFound;
        }

        var title = await db.Trips.Where(t => t.Id == request.TripId).Select(t => t.Title).SingleAsync(cancellationToken).ConfigureAwait(false);
        var text = role == TripRole.Editor ? $"You can now edit “{title}”." : $"You can now see “{title}” but not edit it.";
        await notifier.NotifyAsync([request.MemberId], new("trip.role", text, $"/trips/{request.TripId}", request.UserId, $"trip:{request.TripId}:role"), cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

/// <summary>The owner removes someone, or a member leaves.</summary>
internal sealed record RemoveMemberCommand(Guid UserId, Guid TripId, Guid MemberId) : IRequest<Unit>;

internal sealed class RemoveMemberHandler(TripsDbContext db, MemberRemoval removal, IPeople people, INotifier notifier) : IRequestHandler<RemoveMemberCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveMemberCommand request, CancellationToken cancellationToken)
    {
        var trip = await db.VisibleTo(request.UserId).AsNoTracking().Include(t => t.Members).SingleOrDefaultAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false);
        if (trip is null)
        {
            return TripErrors.NotFound;
        }

        var owner = trip.Members.Single(m => m.Role == TripRole.Owner).UserId;
        if (request.MemberId == owner)
        {
            return request.UserId == owner ? SharingErrors.OwnerStays : SharingErrors.OwnerOnly;
        }

        var leaving = request.MemberId == request.UserId;
        if (!leaving && request.UserId != owner)
        {
            return SharingErrors.OwnerOnly;
        }

        if (trip.Members.All(m => m.UserId != request.MemberId))
        {
            return Unit.Value; // Already gone.
        }

        await removal.RemoveAsync(request.TripId, request.MemberId, cancellationToken).ConfigureAwait(false);
        if (leaving)
        {
            var names = await people.NamesAsync([request.UserId], cancellationToken).ConfigureAwait(false);
            await notifier.NotifyAsync([owner], new("trip.left", $"{names.Of(request.UserId)} left “{trip.Title}”.", $"/trips/{trip.Id}?tab=people", request.UserId), cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await notifier.NotifyAsync([request.MemberId], new("trip.removed", $"You are no longer on “{trip.Title}”. Any files you added to it were deleted.", null, request.UserId), cancellationToken).ConfigureAwait(false);
        }

        return Unit.Value;
    }
}

// ---- Invitations: the owner's side ----

internal sealed record InviteCommand(Guid UserId, Guid TripId, InviteRequest Body) : IRequest<SentInvitationResponse>;

internal sealed class InviteValidator : AbstractValidator<InviteCommand>
{
    public InviteValidator()
    {
        RuleFor(x => x.Body.Email).NotEmpty().WithMessage("Enter their email address.").MaximumLength(254).EmailAddress().WithMessage("Enter a full email address, such as name@example.com.").OverridePropertyName("email");
        RuleFor(x => x.Body.Role).MustBeGrantable();
    }
}

internal sealed class InviteHandler(TripsDbContext db, IPeople people, IUserContacts contacts, InvitationEmails emails, IClock clock) : IRequestHandler<InviteCommand, SentInvitationResponse>
{
    public async Task<Result<SentInvitationResponse>> Handle(InviteCommand request, CancellationToken cancellationToken)
    {
        if (await SharingErrors.RequireOwnerAsync(db, request.UserId, request.TripId, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        var now = clock.UtcNow;
        var address = TripInvitation.Normalise(request.Body.Email);
        var own = await contacts.FindAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        if (own is not null && TripInvitation.Normalise(own.Email) == address)
        {
            return TripErrors.Invalid("email", "That’s your own address.");
        }

        var earlier = await db.Invitations.Where(i => i.TripId == request.TripId && i.Email == address).ToListAsync(cancellationToken).ConfigureAwait(false);
        if (earlier.Any(i => i.Status == InvitationStatus.Declined))
        {
            return SharingErrors.Declined;
        }

        if (earlier.Any(i => i.Status == InvitationStatus.Pending && i.ExpiresAt > now))
        {
            return SharingErrors.AlreadyInvited;
        }

        var count = await db.Members.CountAsync(m => m.TripId == request.TripId, cancellationToken).ConfigureAwait(false)
            + await db.Invitations.CountAsync(i => i.TripId == request.TripId && i.Status == InvitationStatus.Pending && i.ExpiresAt > now, cancellationToken).ConfigureAwait(false);
        if (count >= TripInvitation.MaxPeople)
        {
            return SharingErrors.Full;
        }

        // Withdrawn invitations count too, or inviting and withdrawing in a loop would send without limit.
        var since = now.AddDays(-1);
        if (await db.Invitations.CountAsync(i => i.InvitedBy == request.UserId && i.CreatedAt > since, cancellationToken).ConfigureAwait(false) >= TripInvitation.MaxPerDay)
        {
            return SharingErrors.TooManyInvitations;
        }

        foreach (var expired in earlier.Where(i => i.Status == InvitationStatus.Pending))
        {
            expired.Status = InvitationStatus.Revoked;
        }

        var invitation = new TripInvitation(Ids.New())
        {
            TripId = request.TripId,
            Email = address,
            Role = Enum.Parse<TripRole>(request.Body.Role),
            InvitedBy = request.UserId,
            Status = InvitationStatus.Pending,
            CreatedAt = now,
            ExpiresAt = now.AddDays(TripInvitation.ValidDays),
        };
        db.Invitations.Add(invitation);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return SharingErrors.AlreadyInvited; // A double click, or two tabs.
        }

        var trip = await db.Trips.AsNoTracking().SingleAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false);
        var names = await people.NamesAsync([request.UserId], cancellationToken).ConfigureAwait(false);
        await emails.SendAsync(invitation, names.Of(request.UserId), trip, cancellationToken).ConfigureAwait(false);
        return new SentInvitationResponse(invitation.Id, invitation.Email, invitation.Role.ToString(), invitation.Status.ToString(), invitation.ExpiresAt);
    }
}

internal sealed record RevokeInvitationCommand(Guid UserId, Guid TripId, Guid InvitationId) : IRequest<Unit>;

internal sealed class RevokeInvitationHandler(TripsDbContext db) : IRequestHandler<RevokeInvitationCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RevokeInvitationCommand request, CancellationToken cancellationToken)
    {
        if (await SharingErrors.RequireOwnerAsync(db, request.UserId, request.TripId, cancellationToken).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        await db.Invitations.Where(i => i.Id == request.InvitationId && i.TripId == request.TripId && i.Status == InvitationStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvitationStatus.Revoked), cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

// ---- Invitations: the invited person's side ----

/// <summary>Finds invitations by the caller's confirmed address, which is the only thing that opens them.</summary>
internal static class InvitationAccess
{
    public static async Task<IQueryable<TripInvitation>?> OpenForAsync(TripsDbContext db, IUserContacts contacts, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        var contact = await contacts.FindAsync(userId, ct).ConfigureAwait(false);
        if (contact is null)
        {
            return null;
        }

        var address = TripInvitation.Normalise(contact.Email);
        return db.Invitations.Where(i => i.Email == address && i.Status == InvitationStatus.Pending && i.ExpiresAt > now);
    }
}

internal sealed record MyInvitationsQuery(Guid UserId) : IRequest<IReadOnlyList<ReceivedInvitationResponse>>;

internal sealed class MyInvitationsHandler(TripsDbContext db, IPeople people, IUserContacts contacts, IClock clock) : IRequestHandler<MyInvitationsQuery, IReadOnlyList<ReceivedInvitationResponse>>
{
    public async Task<Result<IReadOnlyList<ReceivedInvitationResponse>>> Handle(MyInvitationsQuery request, CancellationToken cancellationToken)
    {
        var open = await InvitationAccess.OpenForAsync(db, contacts, request.UserId, clock.UtcNow, cancellationToken).ConfigureAwait(false);
        if (open is null)
        {
            return Array.Empty<ReceivedInvitationResponse>();
        }

        var rows = await (from i in open.AsNoTracking()
                          join t in db.Trips on i.TripId equals t.Id
                          where !t.Members.Any(m => m.UserId == request.UserId)
                          orderby i.CreatedAt descending
                          select new { i.Id, i.Role, i.InvitedBy, i.ExpiresAt, t.Title, t.StartDate, t.EndDate }).Take(50).ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await people.NamesAsync([.. rows.Select(r => r.InvitedBy).Distinct()], cancellationToken).ConfigureAwait(false);
        return rows.Select(r => new ReceivedInvitationResponse(r.Id, r.Title, r.StartDate, r.EndDate, names.Of(r.InvitedBy), r.Role.ToString(), r.ExpiresAt)).ToList();
    }
}

/// <summary>Accepts or declines. Accepting answers with the trip to open.</summary>
internal sealed record AnswerInvitationCommand(Guid UserId, Guid InvitationId, bool Accept) : IRequest<CreatedResponse>;

internal sealed class AnswerInvitationHandler(TripsDbContext db, IPeople people, IUserContacts contacts, INotifier notifier, ILiveUpdates live, ITripAudience audience, IClock clock)
    : IRequestHandler<AnswerInvitationCommand, CreatedResponse>
{
    public async Task<Result<CreatedResponse>> Handle(AnswerInvitationCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        var open = await InvitationAccess.OpenForAsync(db, contacts, request.UserId, now, cancellationToken).ConfigureAwait(false);
        var invitation = open is null ? null : await open.AsNoTracking().SingleOrDefaultAsync(i => i.Id == request.InvitationId, cancellationToken).ConfigureAwait(false);
        if (invitation is null)
        {
            return SharingErrors.InvitationNotFound;
        }

        var joined = false;
        if (request.Accept)
        {
            if (await db.Members.CountAsync(m => m.TripId == invitation.TripId, cancellationToken).ConfigureAwait(false) >= TripInvitation.MaxPeople)
            {
                return SharingErrors.Full;
            }

            if (await db.Members.CountAsync(m => m.UserId == request.UserId, cancellationToken).ConfigureAwait(false) >= Trip.MaxPerUser)
            {
                return TripErrors.TooManyTrips;
            }

            // One statement: it joins only if the invitation is still open, so one withdrawn at this moment lets nobody in.
            var id = invitation.Id;
            var userId = request.UserId;
            joined = await db.Database.ExecuteSqlAsync($"""
                WITH used AS (
                    UPDATE trips.trip_invitations SET status = 'Accepted' WHERE id = {id} AND status = 'Pending' RETURNING trip_id, role)
                INSERT INTO trips.trip_members (trip_id, user_id, role, joined_at)
                SELECT trip_id, {userId}, role, {now} FROM used
                ON CONFLICT (trip_id, user_id) DO NOTHING
                """, cancellationToken).ConfigureAwait(false) > 0;
            if (!joined && !await db.Members.AnyAsync(m => m.TripId == invitation.TripId && m.UserId == request.UserId, cancellationToken).ConfigureAwait(false))
            {
                return SharingErrors.InvitationNotFound;
            }
        }
        else
        {
            await db.Invitations.Where(i => i.Id == invitation.Id && i.Status == InvitationStatus.Pending)
                .ExecuteUpdateAsync(s => s.SetProperty(i => i.Status, InvitationStatus.Declined), cancellationToken).ConfigureAwait(false);
        }

        if (joined)
        {
            var title = await db.Trips.Where(t => t.Id == invitation.TripId).Select(t => t.Title).SingleAsync(cancellationToken).ConfigureAwait(false);
            var names = await people.NamesAsync([request.UserId], cancellationToken).ConfigureAwait(false);
            await notifier.NotifyAsync([invitation.InvitedBy], new("trip.joined", $"{names.Of(request.UserId)} joined “{title}”.", $"/trips/{invitation.TripId}?tab=people", request.UserId), cancellationToken).ConfigureAwait(false);
        }

        await live.SendAsync(await audience.MembersAsync(invitation.TripId, cancellationToken).ConfigureAwait(false), TripAreas.ChangedEvent, new { tripId = invitation.TripId, area = "members" }).ConfigureAwait(false);
        return new CreatedResponse(invitation.TripId);
    }
}
