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
