using System.Globalization;
using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Features;

internal sealed class MeReader(IdentityModuleDbContext db)
{
    public async Task<MeResponse?> ReadAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Profile)
            .Include(u => u.Preferences)
            .SingleOrDefaultAsync(u => u.Id == userId, ct).ConfigureAwait(false);
        if (user is null)
        {
            return null;
        }

        var roles = await (from ur in db.UserRoles
                           join r in db.Roles on ur.RoleId equals r.Id
                           where ur.UserId == userId
                           orderby r.Name
                           select r.Name!).ToListAsync(ct).ConfigureAwait(false);
        return Map(user, roles);
    }

    internal static MeResponse Map(AtlasUser user, IReadOnlyList<string> roles) => new(
        user.Id,
        user.Email!,
        user.CreatedAt,
        new ProfileResponse(
            user.Profile.DisplayName,
            user.Profile.Handle,
            user.Profile.Bio,
            user.Profile.HomeCity,
            user.Profile.Visibility.ToString().ToLowerInvariant(),
            user.Profile.Discoverable,
            AvatarUrl("/api/v1/me/avatar", user.Profile)),
        new PreferencesResponse(
            user.Preferences.Currency,
            user.Preferences.DistanceUnit == DistanceUnit.Miles ? "mi" : "km",
            user.Preferences.TravelStyles),
        roles);

    /// <summary>Versioned so the browser fetches the new picture right after a change.</summary>
    internal static string? AvatarUrl(string path, UserProfile profile) =>
        profile.AvatarBlobName is null || profile.AvatarUpdatedAt is null
            ? null
            : $"{path}?v={profile.AvatarUpdatedAt.Value.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture)}";
}
