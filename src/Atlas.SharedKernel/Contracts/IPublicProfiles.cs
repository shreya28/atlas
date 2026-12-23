namespace Atlas.SharedKernel.Contracts;

/// <summary>
/// A profile as others may see it. <see cref="TravelStyles"/> is empty unless the person chose to be listed for travellers
/// with similar interests. <see cref="IsPublic"/> is false only when people look at their own private profile.
/// </summary>
public sealed record PublicPerson(Guid Id, string DisplayName, string? Handle, string? Bio, string? HomeCity, string? AvatarUrl, IReadOnlyList<string> TravelStyles, bool IsPublic);

/// <summary>Who to list: people who chose to be found, in order of handle.</summary>
public sealed record PeopleSearch(string? Text, string? Style, string? AfterHandle, int Take);

/// <summary>Public profiles for the community (implemented by Identity). A private profile is simply not there, except to its owner.</summary>
public interface IPublicProfiles
{
    Task<IReadOnlyDictionary<Guid, PublicPerson>> FindAsync(IReadOnlyCollection<Guid> userIds, Guid? viewerId, CancellationToken cancellationToken);

    Task<PublicPerson?> FindByHandleAsync(string handle, Guid? viewerId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PublicPerson>> SearchAsync(PeopleSearch search, CancellationToken cancellationToken);
}
