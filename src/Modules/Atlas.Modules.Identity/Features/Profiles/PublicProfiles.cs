using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Persistence;
using Atlas.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Features.Profiles;

internal sealed class PublicProfiles(IdentityModuleDbContext db) : IPublicProfiles
{
    public async Task<IReadOnlyDictionary<Guid, PublicPerson>> FindAsync(IReadOnlyCollection<Guid> userIds, Guid? viewerId, CancellationToken cancellationToken) =>
        (await ReadAsync(db.Profiles.Where(p => userIds.Contains(p.UserId) && (p.Visibility == ProfileVisibility.Public || p.UserId == viewerId)), cancellationToken).ConfigureAwait(false))
        .ToDictionary(p => p.Id);

    public async Task<PublicPerson?> FindByHandleAsync(string handle, Guid? viewerId, CancellationToken cancellationToken) =>
        (await ReadAsync(db.Profiles.Visible(handle, viewerId), cancellationToken).ConfigureAwait(false)).SingleOrDefault();

    public async Task<IReadOnlyList<PublicPerson>> SearchAsync(PeopleSearch search, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(search);
        var found = db.Profiles.Where(p => p.Discoverable && p.Visibility == ProfileVisibility.Public && p.Handle != null);
        if (!string.IsNullOrWhiteSpace(search.Text))
        {
            var like = $"%{search.Text.Trim().Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal)}%";
            found = found.Where(p => EF.Functions.ILike(p.DisplayName, like) || EF.Functions.ILike((string)(object)p.Handle!, like) || (p.HomeCity != null && EF.Functions.ILike(p.HomeCity, like)));
        }

        if (search.Style is { } style)
        {
            found = found.Where(p => db.Preferences.Any(x => x.UserId == p.UserId && x.TravelStyles.Contains(style)));
        }

        if (search.AfterHandle is { } after)
        {
#pragma warning disable CA1309 // Translated to SQL: the column's own rules (citext) compare, as they also sort.
            found = found.Where(p => string.Compare(p.Handle, after) > 0);
#pragma warning restore CA1309
        }

        return await ReadAsync(found.OrderBy(p => p.Handle).Take(search.Take), cancellationToken).ConfigureAwait(false);
    }

    private async Task<List<PublicPerson>> ReadAsync(IQueryable<UserProfile> profiles, CancellationToken ct)
    {
        var rows = await profiles.AsNoTracking()
            .Select(p => new { Profile = p, Styles = p.Discoverable ? db.Preferences.Where(x => x.UserId == p.UserId).Select(x => x.TravelStyles).FirstOrDefault() : null })
            .ToListAsync(ct).ConfigureAwait(false);
        return [.. rows.Select(r => new PublicPerson(
            r.Profile.UserId, r.Profile.DisplayName, r.Profile.Handle, r.Profile.Bio, r.Profile.HomeCity,
            r.Profile.Handle is { } handle ? MeReader.AvatarUrl($"/api/v1/profiles/{Uri.EscapeDataString(handle)}/avatar", r.Profile) : null,
            r.Styles ?? [], r.Profile.Visibility == ProfileVisibility.Public))];
    }
}
