using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Features;

/// <summary>
/// Makes somebody a moderator or an admin, or ends it. There is no page or API for this on purpose: only whoever runs the migration
/// service against the database can. A new security stamp makes them sign in again, so that the change counts at once.
/// </summary>
public static class RoleGrants
{
    public static Task<bool> SetModeratorAsync(IdentityModuleDbContext db, string email, bool moderator, CancellationToken cancellationToken) =>
        SetAsync(db, email, AtlasRoles.Moderator, moderator, cancellationToken);

    /// <summary>An admin sees the AI dashboard and can do everything a moderator can.</summary>
    public static Task<bool> SetAdminAsync(IdentityModuleDbContext db, string email, bool admin, CancellationToken cancellationToken) =>
        SetAsync(db, email, AtlasRoles.Admin, admin, cancellationToken);

    private static async Task<bool> SetAsync(IdentityModuleDbContext db, string email, string name, bool grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        var normalized = email.Trim().ToUpperInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.NormalizedEmail == normalized && u.EmailConfirmed, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return false;
        }

        var role = await db.Roles.Where(r => r.Name == name).Select(r => r.Id).SingleAsync(cancellationToken).ConfigureAwait(false);
        var held = await db.UserRoles.SingleOrDefaultAsync(r => r.UserId == user.Id && r.RoleId == role, cancellationToken).ConfigureAwait(false);
        if (grant == (held is not null))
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
