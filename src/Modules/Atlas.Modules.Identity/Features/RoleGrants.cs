using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Features;

/// <summary>
/// Makes somebody a moderator, or ends it. There is no page or API for this on purpose: only whoever runs the migration
/// service against the database can. A new security stamp makes them sign in again, so that the change counts at once.
/// </summary>
public static class RoleGrants
{
    public static async Task<bool> SetModeratorAsync(IdentityModuleDbContext db, string email, bool moderator, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var normalized = email.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized && u.EmailConfirmed, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return false;
        }

        var role = await db.Roles.Where(r => r.Name == AtlasRoles.Moderator).Select(r => r.Id).SingleAsync(cancellationToken).ConfigureAwait(false);
        var held = await db.UserRoles.SingleOrDefaultAsync(r => r.UserId == user.Id && r.RoleId == role, cancellationToken).ConfigureAwait(false);
        if (moderator == (held is not null))
        {
            return true;
        }

        if (held is null)
        {
            db.UserRoles.Add(new() { UserId = user.Id, RoleId = role });
        }
        else
        {
            db.UserRoles.Remove(held);
        }

        user.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}
