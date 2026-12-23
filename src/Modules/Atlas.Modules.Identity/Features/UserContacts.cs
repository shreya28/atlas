using Atlas.Modules.Identity.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Features;

/// <summary>Email and name for messages a person asked for. Only confirmed addresses are returned.</summary>
internal sealed class UserContacts(IdentityModuleDbContext db) : IUserContacts
{
    public async Task<UserContact?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.EmailConfirmed && u.Email != null)
            .Select(u => new UserContact(u.Email!, u.Profile.DisplayName))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
}

/// <summary>Display names only. A private profile still shows its name to people it shares a trip with; nothing else.</summary>
internal sealed class People(IdentityModuleDbContext db) : IPeople
{
    public async Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken) =>
        await db.Profiles.AsNoTracking().Where(p => userIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, p => p.DisplayName, cancellationToken).ConfigureAwait(false);
}
