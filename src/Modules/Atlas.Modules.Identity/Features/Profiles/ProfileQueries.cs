using Atlas.Modules.Identity.Avatars;
using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Identity.Features.Profiles;

/// <summary>
/// Other people's profiles. Private profiles answer 404, never 403, so their existence is not revealed.
/// The visibility filter is part of the query itself.
/// </summary>
internal static class ProfileAccess
{
    public static readonly Error NotFound = Error.NotFound("profile.not_found", "There is no public profile with that handle.");

    public static IQueryable<UserProfile> Visible(this IQueryable<UserProfile> profiles, string handle, Guid? viewerId) =>
        profiles.Where(p => p.Handle == handle && (p.Visibility == ProfileVisibility.Public || p.UserId == viewerId));
}

internal sealed record GetPublicProfileQuery(string Handle, Guid? ViewerId) : IRequest<PublicProfileResponse>;

internal sealed class GetPublicProfileHandler(IdentityModuleDbContext db) : IRequestHandler<GetPublicProfileQuery, PublicProfileResponse>
{
    public async Task<Result<PublicProfileResponse>> Handle(GetPublicProfileQuery request, CancellationToken cancellationToken)
    {
        var profile = await db.Profiles.AsNoTracking().Visible(request.Handle, request.ViewerId)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return profile is null
            ? ProfileAccess.NotFound
            : new PublicProfileResponse(profile.DisplayName, profile.Handle!, profile.Bio, profile.HomeCity,
                MeReader.AvatarUrl($"/api/v1/profiles/{Uri.EscapeDataString(profile.Handle!)}/avatar", profile));
    }
}

internal sealed record GetPublicAvatarQuery(string Handle, Guid? ViewerId) : IRequest<byte[]>;

internal sealed class GetPublicAvatarHandler(IdentityModuleDbContext db, AvatarStore store) : IRequestHandler<GetPublicAvatarQuery, byte[]>
{
    public async Task<Result<byte[]>> Handle(GetPublicAvatarQuery request, CancellationToken cancellationToken)
    {
        var name = await db.Profiles.AsNoTracking().Visible(request.Handle, request.ViewerId)
            .Select(p => p.AvatarBlobName).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var bytes = name is null ? null : await store.ReadAsync(name, cancellationToken).ConfigureAwait(false);
        return bytes is null ? ProfileAccess.NotFound : bytes;
    }
}
