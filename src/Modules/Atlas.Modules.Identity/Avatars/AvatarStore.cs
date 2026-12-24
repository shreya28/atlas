using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Files;

namespace Atlas.Modules.Identity.Avatars;

/// <summary>Private profile pictures. They are only ever served through the API, after an access check.</summary>
internal sealed class AvatarStore(IFileStore files)
{
    private const string Area = "avatars";

    public async Task<string> SaveAsync(Guid userId, byte[] webp, CancellationToken ct)
    {
        var name = $"{userId}/{Ids.New()}.webp";
        await files.SaveAsync(Area, name, webp, "image/webp", ct).ConfigureAwait(false);
        return name;
    }

    public Task<byte[]?> ReadAsync(string name, CancellationToken ct) => files.ReadAsync(Area, name, ct);

    public Task DeleteAsync(string? name, CancellationToken ct) => name is null ? Task.CompletedTask : files.DeleteAsync(Area, name, ct);
}
