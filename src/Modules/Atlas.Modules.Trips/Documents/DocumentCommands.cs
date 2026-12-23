using Atlas.Modules.Trips.Domain;
using Atlas.Modules.Trips.Features;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Trips.Documents;

internal sealed record ListDocumentsQuery(Guid UserId, Guid TripId) : IRequest<DocumentListResponse>;

/// <summary>A document is its uploader's alone until they share it with the trip. Being on the trip is not enough, and nor is owning it.</summary>
internal static class DocumentAccess
{
    public static IQueryable<TripDocument> DocumentsVisibleTo(this TripsDbContext db, Guid userId) =>
        db.Documents.Where(d => (d.IsShared || d.UploadedBy == userId) && db.VisibleTo(userId).Any(t => t.Id == d.TripId));

    public static DocumentResponse ToResponse(TripDocument d, Guid userId, string addedBy) =>
        new(d.Id, d.FileName, d.ContentType, d.SizeBytes, d.Kind, d.CreatedAt, d.IsShared, d.UploadedBy == userId, addedBy);
}

internal sealed class ListDocumentsHandler(TripsDbContext db, IPeople people) : IRequestHandler<ListDocumentsQuery, DocumentListResponse>
{
    public async Task<Result<DocumentListResponse>> Handle(ListDocumentsQuery request, CancellationToken cancellationToken)
    {
        if (!await db.VisibleTo(request.UserId).AnyAsync(t => t.Id == request.TripId, cancellationToken).ConfigureAwait(false))
        {
            return TripErrors.NotFound;
        }

        var documents = await db.DocumentsVisibleTo(request.UserId).AsNoTracking().Where(d => d.TripId == request.TripId)
            .OrderByDescending(d => d.CreatedAt)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var names = await people.NamesAsync([.. documents.Select(d => d.UploadedBy).Distinct()], cancellationToken).ConfigureAwait(false);
        var used = await db.Documents.Where(d => d.UploadedBy == request.UserId).SumAsync(d => d.SizeBytes, cancellationToken).ConfigureAwait(false);
        return new DocumentListResponse([.. documents.Select(d => DocumentAccess.ToResponse(d, request.UserId, names.GetValueOrDefault(d.UploadedBy) ?? "Someone"))], used, TripDocument.QuotaBytesPerUser);
    }
}

internal sealed record UploadDocumentCommand(Guid UserId, Guid TripId, string? FileName, string? Kind, byte[] Content, bool Share = false) : IRequest<DocumentResponse>;

internal sealed partial class UploadDocumentHandler(TripsDbContext db, DocumentStore store, IPeople people, IClock clock, ILogger<UploadDocumentHandler> logger) : IRequestHandler<UploadDocumentCommand, DocumentResponse>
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
            IsShared = request.Share,
            CreatedAt = clock.UtcNow,
        };

        // Stored exactly as uploaded: these are the traveller's own private papers.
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

        var names = await people.NamesAsync([request.UserId], cancellationToken).ConfigureAwait(false);
        return DocumentAccess.ToResponse(document, request.UserId, names.GetValueOrDefault(request.UserId) ?? "You");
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
        var document = await db.DocumentsVisibleTo(request.UserId).AsNoTracking()
            .Where(d => d.Id == request.DocumentId && d.TripId == request.TripId)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (document is null)
        {
            return TripErrors.ItemNotFound;
        }

        var content = await store.ReadAsync(document.BlobName, cancellationToken).ConfigureAwait(false);
        return content is null ? TripErrors.ItemNotFound : new DocumentFile(document.FileName, document.ContentType, content);
    }
}

/// <summary>Shares a document with everyone on the trip, or takes it back. Only the person who added it.</summary>
internal sealed record ShareDocumentCommand(Guid UserId, Guid TripId, Guid DocumentId, bool Share) : IRequest<Unit>;

internal sealed class ShareDocumentHandler(TripsDbContext db) : IRequestHandler<ShareDocumentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ShareDocumentCommand request, CancellationToken cancellationToken)
    {
        var changed = await db.DocumentsVisibleTo(request.UserId)
            .Where(d => d.Id == request.DocumentId && d.TripId == request.TripId && d.UploadedBy == request.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.IsShared, request.Share), cancellationToken).ConfigureAwait(false);
        return changed == 0 ? TripErrors.ItemNotFound : Unit.Value;
    }
}

internal sealed record RemoveDocumentCommand(Guid UserId, Guid TripId, Guid DocumentId) : IRequest<Unit>;

internal sealed class RemoveDocumentHandler(TripsDbContext db, DocumentStore store) : IRequestHandler<RemoveDocumentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(RemoveDocumentCommand request, CancellationToken cancellationToken)
    {
        // Only the person who added it, whatever their role is now.
        var document = await db.DocumentsVisibleTo(request.UserId)
            .Where(d => d.Id == request.DocumentId && d.TripId == request.TripId && d.UploadedBy == request.UserId)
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
