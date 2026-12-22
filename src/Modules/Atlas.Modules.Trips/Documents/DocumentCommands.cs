using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Features;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Trips.Documents;

internal sealed record ListDocumentsQuery(Guid UserId, Guid TripId) : IRequest<DocumentListResponse>;

internal sealed class ListDocumentsHandler(TripsDbContext db) : IRequestHandler<ListDocumentsQuery, DocumentListResponse>
{
    public async Task<Result<DocumentListResponse>> Handle(ListDocumentsQuery request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var documents = await db.Documents.AsNoTracking().Where(d => d.TripId == request.TripId)
            .OrderByDescending(d => d.CreatedAt)
            .Select(d => new DocumentResponse(d.Id, d.FileName, d.ContentType, d.SizeBytes, d.Kind, d.CreatedAt))
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var used = await db.Documents.Where(d => d.UploadedBy == request.UserId).SumAsync(d => d.SizeBytes, cancellationToken).ConfigureAwait(false);
        return new DocumentListResponse(documents, used, TripDocument.QuotaBytesPerUser);
    }
}

internal sealed record UploadDocumentCommand(Guid UserId, Guid TripId, string? FileName, string? Kind, byte[] Content) : IRequest<DocumentResponse>;

internal sealed partial class UploadDocumentHandler(TripsDbContext db, DocumentStore store, IClock clock, ILogger<UploadDocumentHandler> logger) : IRequestHandler<UploadDocumentCommand, DocumentResponse>
{
    public async Task<Result<DocumentResponse>> Handle(UploadDocumentCommand request, CancellationToken cancellationToken)
    {
        if (!await db.CanEditAsync(request.UserId, request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var kind = (request.Kind ?? "other").ToLowerInvariant();
        if (!DocumentKinds.All.Contains(kind))
        {
            return TripErrors.Invalid("kind", "Choose what kind of document this is.");
        }

        if (request.Content.Length == 0 || request.Content.Length > TripDocument.MaxBytes)
        {
            return TripErrors.Invalid("file", "Choose a file of up to 10 MB.");
        }

        var type = FileSignatures.Detect(request.Content);
        if (type is null)
        {
            return TripErrors.Invalid("file", "Upload a PDF, JPEG, PNG or WebP file.");
        }

        if (await db.Documents.CountAsync(d => d.TripId == request.TripId, cancellationToken).ConfigureAwait(false) >= TripDocument.MaxPerTrip)
        {
            return TripErrors.DocumentsFull;
        }

        var used = await db.Documents.Where(d => d.UploadedBy == request.UserId).SumAsync(d => d.SizeBytes, cancellationToken).ConfigureAwait(false);
        if (used + request.Content.Length > TripDocument.QuotaBytesPerUser)
        {
            return TripErrors.StorageFull;
        }

        var id = Ids.New();
        var document = new TripDocument(id)
        {
            TripId = request.TripId,
            UploadedBy = request.UserId,
            BlobName = DocumentStore.NameFor(request.TripId, id),
            FileName = FileSignatures.SafeFileName(request.FileName, type.Value.Extension),
            ContentType = type.Value.ContentType,
            SizeBytes = request.Content.Length,
            Kind = kind,
            CreatedAt = clock.UtcNow,
        };

        // Stored exactly as uploaded: these are the traveller's own private papers, never shown to anyone else.
        await store.SaveAsync(document.BlobName, request.Content, document.ContentType, cancellationToken).ConfigureAwait(false);
        db.Documents.Add(document);
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is DbUpdateException or OperationCanceledException)
        {
            // No row points at the file, so remove it rather than leave a private file nobody can see or delete.
            LogOrphanRemoved(ex);
            await store.DeleteAsync(document.BlobName, CancellationToken.None).ConfigureAwait(false);
            throw;
        }

        return new DocumentResponse(document.Id, document.FileName, document.ContentType, document.SizeBytes, document.Kind, document.CreatedAt);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Removing the file of a document that could not be saved")]
    private partial void LogOrphanRemoved(Exception ex);
}

internal sealed record DocumentFile(string FileName, string ContentType, byte[] Content);

internal sealed record GetDocumentFileQuery(Guid UserId, Guid TripId, Guid DocumentId) : IRequest<DocumentFile>;

internal sealed class GetDocumentFileHandler(TripsDbContext db, DocumentStore store) : IRequestHandler<GetDocumentFileQuery, DocumentFile>
{
    public async Task<Result<DocumentFile>> Handle(GetDocumentFileQuery request, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking()
            .Where(d => d.Id == request.DocumentId && d.TripId == request.TripId && db.VisibleTo(request.UserId).Any(t => t.Id == d.TripId))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return TripErrors.ItemNotFound;
        }

        var content = await store.ReadAsync(document.BlobName, cancellationToken).ConfigureAwait(false);
        return content is null ? TripErrors.ItemNotFound : new DocumentFile(document.FileName, document.ContentType, content);
    }
}

internal sealed record RemoveDocumentCommand(Guid UserId, Guid TripId, Guid DocumentId) : IRequest<Unit>;

internal sealed class RemoveDocumentHandler(TripsDbContext db, DocumentStore store) : IRequestHandler<RemoveDocumentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveDocumentCommand request, CancellationToken cancellationToken)
    {
        var document = await db.Documents
            .Where(d => d.Id == request.DocumentId && d.TripId == request.TripId && db.EditableBy(request.UserId).Any(t => t.Id == d.TripId))
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return Unit.Value; // Already gone.
        }

        await store.DeleteAsync(document.BlobName, cancellationToken).ConfigureAwait(false);
        db.Documents.Remove(document);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
