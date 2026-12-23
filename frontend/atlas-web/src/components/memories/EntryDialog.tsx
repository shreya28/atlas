import { useState } from 'react'
import { TextArea, TextField } from '@/components/forms/fields'
import { MediaGrid } from '@/components/memories/MediaGrid'
import { ChooseFiles, UploadProgress } from '@/components/memories/UploadPanel'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { apiSend, fieldErrors } from '@/lib/api'
import { useMemoryMutation, useTimeline, useUploads, type Journal, type JournalEntry, type MediaItem } from '@/lib/memories'
import { localToday } from '@/lib/trips'

type Props = { journal: Journal; entry?: JournalEntry; open: boolean; onOpenChange: (open: boolean) => void }

export function EntryDialog(props: Props) {
  return (
    <Modal open={props.open} onOpenChange={props.onOpenChange} title={props.entry ? 'Edit entry' : 'New entry'} wide>
      <EntryForm {...props} />
    </Modal>
  )
}

function EntryForm({ journal, entry, onOpenChange }: Props) {
  const [title, setTitle] = useState(entry?.title ?? '')
  const [body, setBody] = useState(entry?.body ?? '')
  const [date, setDate] = useState(entry?.date ?? localToday())
  const [place, setPlace] = useState(entry?.place ?? '')
  const [chosen, setChosen] = useState<MediaItem[]>(entry?.media ?? [])
  const [picking, setPicking] = useState(false)
  const [version] = useState(entry?.version)
  const uploads = useUploads()
  const save = useMemoryMutation(() => {
    const request = { title, body, date, place, mediaIds: chosen.map((m) => m.id), version }
    return apiSend(entry ? 'PUT' : 'POST', `/api/v1/journals/${journal.id}/entries${entry ? `/${entry.id}` : ''}`, request)
  })
  const empty = !body.trim() && chosen.length === 0
  const [tried, setTried] = useState(false)
  const errors: Record<string, string> = { ...fieldErrors(save.error), ...(tried && empty && { body: 'Write something, or add a photo.' }) }
  const ids = new Set(chosen.map((m) => m.id))
  const toggle = (m: MediaItem) => setChosen((now) => (now.some((c) => c.id === m.id) ? now.filter((c) => c.id !== m.id) : [...now, m]))

  return (
    <form
      className="mt-5 space-y-4"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (empty) return
        save.mutate(undefined, { onSuccess: () => onOpenChange(false) })
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label="Date" type="date" value={date} max={localToday()} onChange={(e) => setDate(e.target.value)} error={errors.date} />
        <TextField label="Place (optional)" value={place} maxLength={120} onChange={(e) => setPlace(e.target.value)} error={errors.place} />
      </div>
      <TextField label="Title (optional)" value={title} maxLength={160} onChange={(e) => setTitle(e.target.value)} error={errors.title} />
      <TextArea label="What happened?" rows={8} value={body} maxLength={20000} onChange={(e) => setBody(e.target.value)} error={errors.body} />
      <div>
        <p className="text-sm font-medium text-ink">Photos and videos</p>
        {chosen.length > 0 && (
          <div className="mt-2">
            <MediaGrid label="In this entry" items={chosen} onOpen={toggle} chosen={ids} compact />
            <p className="mt-2 text-sm text-ink-muted">Select one to take it out.</p>
          </div>
        )}
        <div className="mt-3 flex flex-wrap gap-2">
          <ChooseFiles
            label="Upload"
            primary={false}
            busy={uploads.busy}
            onFiles={async (files) => {
              const added = await uploads.start(files, { tripId: journal.trip?.id })
              setChosen((now) => [...now, ...added])
            }}
          />
          <Button type="button" variant="secondary" aria-expanded={picking} onClick={() => setPicking(!picking)}>
            Choose from your memories
          </Button>
        </div>
        <UploadProgress state={uploads} />
        {picking && <Picker chosen={ids} entryId={entry?.id} onToggle={toggle} />}
        {errors.mediaIds && <ModalError error={new Error(errors.mediaIds)} show />}
      </div>
      {journal.visibility === 'trip' && <p className="text-sm text-ink-muted">The people on {journal.trip?.title ?? 'the trip'} will see this entry and its photos.</p>}
      <ModalError error={save.error} show={Object.keys(errors).length === 0} />
      <ModalActions busy={save.isPending} disabled={uploads.busy || !date} submitLabel="Save entry" />
    </form>
  )
}

/** One's own photos that are not in another entry. */
function Picker({ chosen, entryId, onToggle }: { chosen: ReadonlySet<string>; entryId?: string; onToggle: (m: MediaItem) => void }) {
  const timeline = useTimeline('', true)
  const free = timeline.data?.pages.flatMap((p) => p.items.flatMap((i) => (i.media && (!i.media.entryId || i.media.entryId === entryId) ? [i.media] : []))) ?? []
  return (
    <div className="mt-3 max-h-72 overflow-y-auto rounded-md border border-line p-3">
      {timeline.isPending ? (
        <p className="text-sm text-ink-muted">Loading…</p>
      ) : timeline.isError ? (
        <p className="text-sm text-danger">{timeline.error.message}</p>
      ) : free.length === 0 ? (
        <p className="text-sm text-ink-muted">You have no photos that aren’t already in an entry.</p>
      ) : (
        <MediaGrid label="Your photos and videos" items={free} onOpen={onToggle} chosen={chosen} compact />
      )}
      {timeline.hasNextPage && (
        <Button type="button" variant="ghost" size="sm" className="mt-3" disabled={timeline.isFetchingNextPage} onClick={() => timeline.fetchNextPage()}>
          Show older ones
        </Button>
      )}
    </div>
  )
}
