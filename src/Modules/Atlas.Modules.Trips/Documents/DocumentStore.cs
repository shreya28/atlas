using Atlas.SharedKernel.Files;

namespace Atlas.Modules.Trips.Documents;

/// <summary>Private trip documents, named <c>{tripId}/{documentId}</c>. Served only through the API after an access check.</summary>
internal sealed class DocumentStore(IFileStore files)
{
    private const string Area = "trip-documents";

    public static string NameFor(Guid tripId, Guid documentId) => $"{tripId}/{documentId}";

    public Task SaveAsync(string name, byte[] content, string contentType, CancellationToken ct) => files.SaveAsync(Area, name, content, contentType, ct);

    public Task<byte[]?> ReadAsync(string name, CancellationToken ct) => files.ReadAsync(Area, name, ct);

    public Task DeleteAsync(string name, CancellationToken ct) => files.DeleteAsync(Area, name, ct);

    /// <summary>Deletes every file of the trip, including any left behind by an upload that failed half-way.</summary>
    public Task DeleteTripAsync(Guid tripId, CancellationToken ct) => files.DeleteFolderAsync(Area, $"{tripId}", ct);
}
