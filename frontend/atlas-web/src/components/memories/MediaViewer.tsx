import { ChevronLeft, ChevronRight, Download, MapPin, Pencil, Trash2 } from 'lucide-react'
import { useEffect, useState } from 'react'
import { SelectField, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { apiSend, fieldErrors } from '@/lib/api'
import { describeMedia, fileUrl, useAlbums, useMemoryMutation, useTripChoices, type MediaItem } from '@/lib/memories'
import { formatLongDate, localToday } from '@/lib/trips'

type Props = {
  items: MediaItem[]
  openId: string | null
  onOpenChange: (id: string | null) => void
  /** Given inside an album: takes the photo out of it. */
  onRemove?: (id: string) => void
}

/** One photo or video, large, with the ones around it a key press away. */
export function MediaViewer({ items, openId, onOpenChange, onRemove }: Props) {
  const index = items.findIndex((m) => m.id === openId)
  const item = items[index]
  const [mode, setMode] = useState<'view' | 'edit' | 'delete'>('view')
  const go = (by: number) => {
    const next = items[index + by]
    if (next) onOpenChange(next.id)
  }

  useEffect(() => {
    if (!item || mode !== 'view') return
    const onKey = (e: KeyboardEvent) => {
      // Arrow keys belong to a video's own controls and to the album list.
      if (e.target instanceof HTMLVideoElement || e.target instanceof HTMLSelectElement) return
      const next = e.key === 'ArrowRight' ? items[index + 1] : e.key === 'ArrowLeft' ? items[index - 1] : undefined
      if (next) onOpenChange(next.id)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [item, index, items, mode, onOpenChange])

  if (!item) return null
  const close = () => {
    setMode('view')
    onOpenChange(null)
  }

  return (
    <Modal open onOpenChange={(o) => !o && close()} title={item.caption ?? formatLongDate(item.date)} srDescription={describeMedia(item)} full>
      {item.kind === 'photo' ? (
        <img key={item.id} src={fileUrl(item.id)} alt={describeMedia(item)} width={item.width} height={item.height} className="mx-auto mt-4 h-auto max-h-[62dvh] w-auto max-w-full rounded-md bg-surface object-contain" />
      ) : (
        <video key={item.id} src={fileUrl(item.id)} controls preload="metadata" aria-label={describeMedia(item)} className="mx-auto mt-4 max-h-[62dvh] w-full rounded-md bg-ink">
          Your browser can’t play this video. You can download it instead.
        </video>
      )}

      {mode === 'edit' ? (
        <EditForm key={item.id} item={item} onDone={() => setMode('view')} />
      ) : mode === 'delete' ? (
        <DeleteForm item={item} onDone={close} onCancel={() => setMode('view')} />
      ) : (
        <>
          <div className="mt-4 flex flex-wrap items-center justify-between gap-3">
            <div className="text-sm text-ink-muted">
              {item.caption && <p>{formatLongDate(item.date)}</p>}
              {item.place && (
                <p className="flex items-center gap-1.5">
                  <MapPin className="size-4 shrink-0" aria-hidden />
                  {item.place}
                </p>
              )}
              {item.latitude !== null && item.longitude !== null && (
                <p>
                  Taken at {item.latitude.toFixed(4)}, {item.longitude.toFixed(4)}. Only you can see this.
                </p>
              )}
            </div>
            {items.length > 1 && (
              <div className="flex items-center gap-1">
                <Button variant="ghost" size="icon" aria-label="Previous" disabled={index === 0} onClick={() => go(-1)}>
                  <ChevronLeft aria-hidden />
                </Button>
                <span className="text-sm text-ink-muted tabular-nums">
                  {index + 1} of {items.length}
                </span>
                <Button variant="ghost" size="icon" aria-label="Next" disabled={index === items.length - 1} onClick={() => go(1)}>
                  <ChevronRight aria-hidden />
                </Button>
              </div>
            )}
          </div>
          <div className="mt-4 flex flex-wrap items-end gap-2 border-t border-line pt-4">
            <Button asChild variant="secondary">
              <a href={`${fileUrl(item.id)}?download=true`} download>
                <Download aria-hidden />
                Download
              </a>
            </Button>
            {item.isMine && (
              <>
                <Button variant="secondary" onClick={() => setMode('edit')}>
                  <Pencil aria-hidden />
                  Edit details
                </Button>
                {onRemove && (
                  <Button
                    variant="secondary"
                    onClick={() => {
                      onRemove(item.id)
                      close()
                    }}
                  >
                    Take out of album
                  </Button>
                )}
                <Button variant="secondary" onClick={() => setMode('delete')}>
                  <Trash2 aria-hidden />
                  Delete
                </Button>
                {!onRemove && <AddToAlbum key={item.id} mediaId={item.id} />}
              </>
            )}
            <Button variant="ghost" className="ml-auto" onClick={close}>
              Close
            </Button>
          </div>
        </>
      )}
    </Modal>
  )
}

function AddToAlbum({ mediaId }: { mediaId: string }) {
  const albums = useAlbums()
  const own = albums.data?.filter((a) => a.isMine) ?? []
  const add = useMemoryMutation((albumId: string) => apiSend('POST', `/api/v1/albums/${albumId}/items`, { mediaIds: [mediaId] }))
  if (own.length === 0) return null
  return (
    <div className="flex items-end gap-2">
      <SelectField label="Add to album" value="" disabled={add.isPending} onChange={(e) => e.target.value && add.mutate(e.target.value)} className="w-48">
        <option value="">Choose…</option>
        {own.map((a) => (
          <option key={a.id} value={a.id}>
            {a.title}
            {a.visibility === 'trip' ? ' (shared)' : ''}
          </option>
        ))}
      </SelectField>
      <p role="status" className="pb-2.5 text-sm text-ink-muted">
        {add.isSuccess ? 'Added.' : add.isError ? add.error.message : ''}
      </p>
    </div>
  )
}

function EditForm({ item, onDone }: { item: MediaItem; onDone: () => void }) {
  const trips = useTripChoices()
  const [caption, setCaption] = useState(item.caption ?? '')
  const [place, setPlace] = useState(item.place ?? '')
  const [date, setDate] = useState(item.date)
  const [tripId, setTripId] = useState(item.tripId ?? '')
  const [forget, setForget] = useState(false)
  const save = useMemoryMutation(() => apiSend<MediaItem>('PUT', `/api/v1/media/${item.id}`, { caption, place, date, tripId: tripId || null, keepLocation: !forget }))
  const errors = fieldErrors(save.error)
  return (
    <form
      className="mt-5 space-y-4"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        save.mutate(undefined, { onSuccess: onDone })
      }}
    >
      <TextField label="Caption" value={caption} maxLength={500} onChange={(e) => setCaption(e.target.value)} error={errors.caption} hint="Also read out to people who can’t see the photo." />
      <div className="grid gap-4 sm:grid-cols-3">
        <TextField label="Place" value={place} maxLength={120} onChange={(e) => setPlace(e.target.value)} error={errors.place} />
        <TextField label="Date" type="date" value={date} max={localToday()} onChange={(e) => setDate(e.target.value)} error={errors.date} />
        <SelectField label="Trip" value={tripId} onChange={(e) => setTripId(e.target.value)} error={errors.tripId}>
          <option value="">No trip</option>
          {trips.map((t) => (
            <option key={t.id} value={t.id}>
              {t.title}
            </option>
          ))}
        </SelectField>
      </div>
      {item.latitude !== null && (
        <label className="flex items-center gap-2.5 text-sm text-ink">
          <input type="checkbox" checked={forget} onChange={(e) => setForget(e.target.checked)} className="size-4 accent-forest" />
          Forget where it was taken. This can’t be undone.
        </label>
      )}
      <ModalError error={save.error} show={Object.keys(errors).length === 0} />
      <div className="flex justify-end gap-2">
        <Button type="button" variant="secondary" onClick={onDone}>
          Back
        </Button>
        <Button type="submit" disabled={save.isPending || !date}>
          Save details
        </Button>
      </div>
    </form>
  )
}

function DeleteForm({ item, onDone, onCancel }: { item: MediaItem; onDone: () => void; onCancel: () => void }) {
  const remove = useMemoryMutation(() => apiSend('DELETE', `/api/v1/media/${item.id}`))
  return (
    <form
      className="mt-5"
      onSubmit={(e) => {
        e.preventDefault()
        remove.mutate(undefined, { onSuccess: onDone })
      }}
    >
      <p className="font-medium text-ink">Delete this {item.kind} for good?</p>
      <p className="mt-1 text-ink-muted">It also goes from any journal entry and album it’s in. Atlas keeps no copy.</p>
      <ModalError error={remove.error} show />
      <div className="mt-4 flex justify-end gap-2">
        <Button type="button" variant="secondary" onClick={onCancel}>
          Keep it
        </Button>
        <Button type="submit" disabled={remove.isPending} className="bg-danger text-paper hover:bg-danger/90">
          Delete {item.kind}
        </Button>
      </div>
    </form>
  )
}

/** Confirms deleting a journal, an album or an entry. */
export function DeleteDialog({ title, description, label, path, open, onOpenChange, onDeleted }: { title: string; description: string; label: string; path: string; open: boolean; onOpenChange: (o: boolean) => void; onDeleted: () => void }) {
  const remove = useMemoryMutation(() => apiSend('DELETE', path))
  return (
    <Modal open={open} onOpenChange={onOpenChange} title={title} description={description}>
      <form
        className="mt-6"
        onSubmit={(e) => {
          e.preventDefault()
          remove.mutate(undefined, { onSuccess: onDeleted })
        }}
      >
        <ModalError error={remove.error} show />
        <ModalActions busy={remove.isPending} submitLabel={label} danger />
      </form>
    </Modal>
  )
}
