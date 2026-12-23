import { useState } from 'react'
import { SelectField, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { apiSend, fieldErrors } from '@/lib/api'
import { useMemoryMutation, useTripChoices, type TripTag, type Visibility } from '@/lib/memories'

type Existing = { id: string; title: string; trip: TripTag | null; visibility: Visibility; version: number }
type Props = { kind: 'journal' | 'album'; existing?: Existing; open: boolean; onOpenChange: (open: boolean) => void; onSaved: (id: string) => void }

/** Starts or edits a journal or an album: both have a title, a trip and who can see them. */
export function CollectionDialog(props: Props) {
  const { kind, existing, open, onOpenChange } = props
  return (
    <Modal open={open} onOpenChange={onOpenChange} title={existing ? `Edit ${kind}` : kind === 'journal' ? 'New journal' : 'New album'}>
      <CollectionForm {...props} />
    </Modal>
  )
}

function CollectionForm({ kind, existing, onSaved }: Props) {
  const trips = useTripChoices()
  const [title, setTitle] = useState(existing?.title ?? '')
  const [tripId, setTripId] = useState(existing?.trip?.id ?? '')
  const [shared, setShared] = useState(existing?.visibility === 'trip')
  const [version] = useState(existing?.version) // Fixed when the window opens: the page behind it may refresh.
  const save = useMemoryMutation(() => {
    const body = { title, tripId: tripId || null, visibility: shared && tripId ? 'trip' : 'private', version }
    return existing ? apiSend('PUT', `/api/v1/${kind}s/${existing.id}`, body).then(() => existing.id) : apiSend<{ id: string }>('POST', `/api/v1/${kind}s`, body).then((r) => r.id)
  })
  const [tried, setTried] = useState(false)
  const errors: Record<string, string> = { ...fieldErrors(save.error), ...(tried && !title.trim() && { title: `Give the ${kind} a title.` }) }
  return (
    <form
      className="mt-5 space-y-4"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (!title.trim()) return
        save.mutate(undefined, { onSuccess: onSaved })
      }}
    >
      <TextField label="Title" value={title} maxLength={120} onChange={(e) => setTitle(e.target.value)} error={errors.title} />
      <SelectField label="Trip" value={tripId} onChange={(e) => setTripId(e.target.value)} error={errors.tripId}>
        <option value="">No trip</option>
        {trips.map((t) => (
          <option key={t.id} value={t.id}>
            {t.title}
          </option>
        ))}
      </SelectField>
      <fieldset>
        <legend className="text-sm font-medium text-ink">Who can see it</legend>
        <label className="mt-2 flex items-center gap-2.5 text-sm text-ink">
          <input type="radio" name="visibility" checked={!shared || !tripId} onChange={() => setShared(false)} className="size-4 accent-forest" />
          Only you
        </label>
        <label className="mt-2 flex items-start gap-2.5 text-sm text-ink">
          <input type="radio" name="visibility" checked={shared && !!tripId} disabled={!tripId} onChange={() => setShared(true)} className="mt-0.5 size-4 accent-forest" />
          <span className={tripId ? undefined : 'text-ink-muted'}>
            The people on the trip
            <span className="block text-ink-muted">{tripId ? 'They can look at it, photos included, but not change it.' : 'Choose a trip first.'}</span>
          </span>
        </label>
      </fieldset>
      <ModalError error={save.error} show={!errors.title && !errors.tripId} />
      <ModalActions busy={save.isPending} submitLabel={existing ? 'Save changes' : `Create ${kind}`} />
    </form>
  )
}
