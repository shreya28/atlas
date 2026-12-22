import { Download, FileText, Image as ImageIcon, LoaderCircle, Trash2, Upload } from 'lucide-react'
import { useId, useRef, useState } from 'react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, SelectField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { fieldErrors } from '@/lib/api'
import { documentKinds, formatBytes, formatDate, maxDocumentBytes, tripApi, useTripDocuments, useTripMutation, type DocumentKind, type TripDetail, type TripDocument } from '@/lib/trips'

const accepted = 'application/pdf,image/jpeg,image/png,image/webp,.pdf,.jpg,.jpeg,.png,.webp'

export default function DocumentsTab({ trip, canEdit }: { trip: TripDetail; canEdit: boolean }) {
  const docs = useTripDocuments(trip.id)

  return (
    <div className="max-w-3xl">
      <h2 className="font-display text-display-sm text-ink">Documents</h2>
      <p className="mt-2 text-ink-muted">Tickets, bookings, insurance and visas, kept with the trip. Only you can open them; they are never shared or shown publicly.</p>
      {canEdit && <UploadForm tripId={trip.id} />}
      <div className="mt-8">
        {docs.isPending ? (
          <Skeleton className="h-32 w-full" />
        ) : docs.isError ? (
          <LoadError title="The documents couldn’t be loaded" error={docs.error} onRetry={() => docs.refetch()} />
        ) : docs.data.documents.length === 0 ? (
          <EmptyState icon={<FileText className="size-6 text-forest" aria-hidden />} title="No documents yet">
            Upload a PDF or a photo of a ticket, up to 10 MB each.
          </EmptyState>
        ) : (
          <>
            <ul aria-label="Documents" className="divide-y divide-line rounded-lg border border-line bg-raised">
              {docs.data.documents.map((d) => (
                <DocumentRow key={d.id} tripId={trip.id} doc={d} canEdit={canEdit} />
              ))}
            </ul>
            <Usage used={docs.data.usedBytes} quota={docs.data.quotaBytes} />
          </>
        )}
      </div>
    </div>
  )
}

function Usage({ used, quota }: { used: number; quota: number }) {
  const percent = Math.min(100, Math.round((used / quota) * 100))
  return (
    <div className="mt-4">
      <p className="text-sm text-ink-muted" id="storage-label">
        Your documents use {formatBytes(used)} of {formatBytes(quota)} across all trips.
      </p>
      <div role="progressbar" aria-labelledby="storage-label" aria-valuemin={0} aria-valuemax={100} aria-valuenow={percent} className="mt-2 h-1.5 w-full overflow-hidden rounded-full bg-surface">
        <div className="h-full rounded-full bg-forest" style={{ width: `${Math.max(percent, used > 0 ? 1 : 0)}%` }} />
      </div>
    </div>
  )
}

function UploadForm({ tripId }: { tripId: string }) {
  const id = useId()
  const input = useRef<HTMLInputElement>(null)
  const [file, setFile] = useState<File | null>(null)
  const [kind, setKind] = useState<DocumentKind>('ticket')
  const [localError, setLocalError] = useState<string | null>(null)
  const upload = useTripMutation(() => {
    const form = new FormData()
    form.append('file', file as File)
    form.append('kind', kind)
    return tripApi(tripId).send('POST', '/documents', form)
  })
  const errors = upload.isError ? fieldErrors(upload.error) : {}
  const message = localError ?? errors.file ?? errors.kind ?? (upload.isError ? upload.error.message : null)

  return (
    <form
      className="mt-6 rounded-lg border border-line bg-raised p-5"
      onSubmit={(e) => {
        e.preventDefault()
        if (!file) return
        upload.mutate(undefined, {
          onSuccess: () => {
            setFile(null)
            if (input.current) input.current.value = ''
          },
        })
      }}
    >
      <div className="grid gap-4 sm:grid-cols-[minmax(0,1fr)_12rem]">
        <div>
          <label htmlFor={id} className="block text-sm font-medium text-ink">
            File
          </label>
          <input
            ref={input}
            id={id}
            type="file"
            accept={accepted}
            aria-describedby={`${id}-hint`}
            onChange={(e) => {
              const chosen = e.target.files?.[0] ?? null
              upload.reset()
              setLocalError(chosen && chosen.size > maxDocumentBytes ? `That file is ${formatBytes(chosen.size)}. Choose one of up to 10 MB.` : null)
              setFile(chosen && chosen.size <= maxDocumentBytes ? chosen : null)
            }}
            className="mt-1.5 block w-full text-sm text-ink-muted file:mr-3 file:h-10 file:rounded-md file:border file:border-line-strong file:bg-paper file:px-4 file:text-sm file:font-medium file:text-ink hover:file:bg-surface"
          />
          <p id={`${id}-hint`} className="mt-1.5 text-sm text-ink-muted">
            PDF, JPEG, PNG or WebP, up to 10 MB.
          </p>
        </div>
        <SelectField label="Kind" value={kind} onChange={(e) => setKind(e.target.value as DocumentKind)}>
          {Object.entries(documentKinds).map(([k, label]) => (
            <option key={k} value={k}>
              {label}
            </option>
          ))}
        </SelectField>
      </div>
      {message && (
        <div className="mt-4">
          <FormMessage tone="error">{message}</FormMessage>
        </div>
      )}
      {upload.isSuccess && !file && (
        <p role="status" className="mt-4 text-sm text-forest">
          Uploaded.
        </p>
      )}
      <Button type="submit" className="mt-4" disabled={!file || upload.isPending}>
        {upload.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Upload aria-hidden />}
        Upload
      </Button>
    </form>
  )
}

function DocumentRow({ tripId, doc, canEdit }: { tripId: string; doc: TripDocument; canEdit: boolean }) {
  const [confirming, setConfirming] = useState(false)
  const remove = useTripMutation(() => tripApi(tripId).send('DELETE', `/documents/${doc.id}`))
  const Icon = doc.contentType === 'application/pdf' ? FileText : ImageIcon

  return (
    <li className="flex items-center justify-between gap-3 px-5 py-3">
      <div className="flex min-w-0 items-center gap-3">
        <Icon className="size-5 shrink-0 text-ink-muted" aria-hidden />
        <div className="min-w-0">
          <p className="truncate font-medium text-ink">{doc.fileName}</p>
          <p className="text-sm text-ink-muted">
            {documentKinds[doc.kind]} · {formatBytes(doc.sizeBytes)} · Added {formatDate(doc.createdAt.slice(0, 10))}
          </p>
        </div>
      </div>
      <div className="flex shrink-0 gap-0.5">
        <Button asChild variant="ghost" size="icon">
          <a href={`/api/v1/trips/${tripId}/documents/${doc.id}/file`} download={doc.fileName} aria-label={`Download ${doc.fileName}`} title="Download">
            <Download aria-hidden />
          </a>
        </Button>
        {canEdit && (
          <Modal
            open={confirming}
            onOpenChange={(o) => {
              setConfirming(o)
              remove.reset()
            }}
            trigger={
              <Button variant="ghost" size="icon" aria-label={`Delete ${doc.fileName}`} title="Delete">
                <Trash2 aria-hidden />
              </Button>
            }
            title={`Delete ${doc.fileName}?`}
            description="The file is removed for good. Keep your own copy if you still need it."
          >
            <form
              className="mt-6"
              onSubmit={(e) => {
                e.preventDefault()
                remove.mutate(undefined, { onSuccess: () => setConfirming(false) })
              }}
            >
              <ModalError error={remove.error} show />
              <ModalActions busy={remove.isPending} submitLabel="Delete file" danger />
            </form>
          </Modal>
        )}
      </div>
    </li>
  )
}
