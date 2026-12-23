import { useQueryClient } from '@tanstack/react-query'
import { Check, LoaderCircle, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { apiSend, fieldErrors } from '@/lib/api'
import { api, itemsOf, reportReasons, setBlock, useCommunityMutation, usePaged, type Audience, type ListDetail, type ListSummary, type Post, type Subject } from '@/lib/community'
import { currencies, useSession } from '@/lib/session'
import { addDays, localToday, tripsKey } from '@/lib/trips'
import { AudienceField } from './Bits'

type Toggle = { open: boolean; onOpenChange: (open: boolean) => void }

export function ReportDialog({ subject, id, open, onOpenChange }: Toggle & { subject: Subject; id: string }) {
  return (
    <Modal open={open} onOpenChange={onOpenChange} title={`Report this ${subject}`} description="A moderator will look at it. We don’t tell anyone who reported it.">
      <ReportForm subject={subject} id={id} onDone={() => onOpenChange(false)} />
    </Modal>
  )
}

function ReportForm({ subject, id, onDone }: { subject: Subject; id: string; onDone: () => void }) {
  const [reason, setReason] = useState('')
  const [details, setDetails] = useState('')
  const [tried, setTried] = useState(false)
  const send = useCommunityMutation(() => apiSend('POST', `${api}/reports`, { subject, id, reason, details: details.trim() || null }))
  const errors: Record<string, string> = {
    ...fieldErrors(send.error),
    ...(tried && !reason && { reason: 'Choose what is wrong.' }),
    ...(tried && reason === 'other' && !details.trim() && { details: 'Tell us what is wrong.' }),
  }
  if (send.isSuccess)
    return (
      <div className="mt-5 space-y-4">
        <FormMessage tone="success">Thank you. A moderator will look at it.</FormMessage>
        <div className="flex justify-end">
          <Button onClick={onDone}>Done</Button>
        </div>
      </div>
    )
  return (
    <form
      noValidate
      className="mt-5 space-y-4"
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (reason && (reason !== 'other' || details.trim())) send.mutate(undefined)
      }}
    >
      <SelectField label="What is wrong?" value={reason} onChange={(e) => setReason(e.target.value)} error={errors.reason}>
        <option value="">Choose one</option>
        {reportReasons.map((r) => (
          <option key={r.value} value={r.value}>
            {r.label}
          </option>
        ))}
      </SelectField>
      <TextArea label={reason === 'other' ? 'Tell us more' : 'Tell us more (optional)'} rows={3} maxLength={500} value={details} onChange={(e) => setDetails(e.target.value)} error={errors.details} />
      <ModalError error={send.error} show={Object.keys(errors).length === 0} />
      <ModalActions busy={send.isPending} submitLabel="Send report" />
    </form>
  )
}

export function BlockDialog({ person, postId, open, onOpenChange, onBlocked }: Toggle & { person: { id: string; name: string }; postId?: string; onBlocked?: () => void }) {
  const block = useCommunityMutation(setBlock, postId)
  return (
    <Modal
      open={open}
      onOpenChange={onOpenChange}
      title={`Block ${person.name}?`}
      description="You won’t see each other’s posts, comments or profiles while signed in, and neither of you will follow the other. We don’t tell them. Signed out, anyone can still see what is public."
    >
      <form
        className="mt-5 space-y-4"
        onSubmit={(e) => {
          e.preventDefault()
          block.mutate({ id: person.id, on: true }, { onSuccess: () => (onOpenChange(false), onBlocked?.()) })
        }}
      >
        <ModalError error={block.error} show />
        <ModalActions busy={block.isPending} submitLabel="Block" danger />
      </form>
    </Modal>
  )
}

export function DeletePostDialog({ post, open, onOpenChange, onDeleted }: Toggle & { post: Post; onDeleted?: () => void }) {
  const remove = useCommunityMutation(() => apiSend('DELETE', `${api}/posts/${post.id}`), post.id)
  return (
    <Modal open={open} onOpenChange={onOpenChange} title={`Delete this ${post.kind}?`} description="It goes for good, with its comments and likes. Your trip and the photos in your memories stay as they are.">
      <form
        className="mt-5 space-y-4"
        onSubmit={(e) => {
          e.preventDefault()
          remove.mutate(undefined, { onSuccess: () => (onOpenChange(false), onDeleted?.()) })
        }}
      >
        <ModalError error={remove.error} show />
        <ModalActions busy={remove.isPending} submitLabel="Delete" danger />
      </form>
    </Modal>
  )
}

/** Makes a private trip of one's own from a shared itinerary. */
export function CopyTripDialog({ post, open, onOpenChange }: Toggle & { post: Post }) {
  return (
    <Modal open={open} onOpenChange={onOpenChange} title="Make it your trip" description="You get a private copy to change as you like. The author isn’t told.">
      <CopyTripForm post={post} />
    </Modal>
  )
}

function CopyTripForm({ post }: { post: Post }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { data } = useSession()
  const [title, setTitle] = useState(post.title ?? '')
  const [startDate, setStartDate] = useState(() => addDays(localToday(), 30))
  const [currency, setCurrency] = useState(data?.user?.preferences.currency ?? 'INR')
  const [tried, setTried] = useState(false)
  const copy = useCommunityMutation(() => apiSend<{ id: string }>('POST', `${api}/posts/${post.id}/trip`, { title: title.trim(), startDate, currency }))
  const errors: Record<string, string> = { ...fieldErrors(copy.error), ...(tried && !title.trim() && { title: 'Give the trip a name.' }), ...(tried && !startDate && { startDate: 'Choose the first day.' }) }
  return (
    <form
      noValidate
      className="mt-5 space-y-4"
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (!title.trim() || !startDate) return
        copy.mutate(undefined, {
          onSuccess: async ({ id }) => {
            await queryClient.invalidateQueries({ queryKey: tripsKey })
            navigate(`/trips/${id}`)
          },
        })
      }}
    >
      <TextField label="Trip name" value={title} maxLength={120} onChange={(e) => setTitle(e.target.value)} error={errors.title} />
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label="First day" type="date" value={startDate} onChange={(e) => setStartDate(e.target.value)} error={errors.startDate} />
        <SelectField label="Currency" value={currency} onChange={(e) => setCurrency(e.target.value)} error={errors.currency}>
          {currencies.map((c) => (
            <option key={c}>{c}</option>
          ))}
        </SelectField>
      </div>
      <ModalError error={copy.error} show={Object.keys(errors).length === 0} />
      <ModalActions busy={copy.isPending} submitLabel="Make the trip" />
    </form>
  )
}

/** Creates or changes a shared collection. `places` go in from the start (from a bucket-list collection). */
export function ListDialog({ existing, places, name, open, onOpenChange, onSaved }: Toggle & { existing?: ListDetail; places?: string[]; name?: string; onSaved: (id: string) => void }) {
  return (
    <Modal open={open} onOpenChange={onOpenChange} wide title={existing ? 'Edit collection' : 'New collection'} srDescription="A list of places, guides and posts, and who can see it.">
      <ListForm existing={existing} places={places} name={name} onSaved={(id) => (onOpenChange(false), onSaved(id))} />
    </Modal>
  )
}

function ListForm({ existing, places, name, onSaved }: { existing?: ListDetail; places?: string[]; name?: string; onSaved: (id: string) => void }) {
  const { data } = useSession()
  const isPublic = data?.user?.profile.visibility === 'public'
  const [title, setTitle] = useState(existing?.collection.title ?? name ?? '')
  const [description, setDescription] = useState(existing?.collection.description ?? '')
  const [audience, setAudience] = useState<Audience>(existing?.collection.audience ?? (isPublic ? 'public' : 'private'))
  const [tried, setTried] = useState(false)
  const save = useCommunityMutation(async () => {
    const body = { title: title.trim(), description: description.trim() || null, audience, places, version: existing?.version }
    if (!existing) return (await apiSend<{ id: string }>('POST', `${api}/collections`, body)).id
    await apiSend('PUT', `${api}/collections/${existing.collection.id}`, body)
    return existing.collection.id
  })
  const hidden = audience !== 'private' && !isPublic
  const errors: Record<string, string> = { ...fieldErrors(save.error), ...(tried && !title.trim() && { title: 'Give it a title.' }) }
  return (
    <form
      noValidate
      className="mt-5 space-y-4"
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (title.trim() && !hidden) save.mutate(undefined, { onSuccess: onSaved })
      }}
    >
      <TextField label="Title" value={title} maxLength={80} placeholder="Monsoon weekends" onChange={(e) => setTitle(e.target.value)} error={errors.title} />
      <TextArea label="What holds it together? (optional)" rows={3} maxLength={500} value={description} onChange={(e) => setDescription(e.target.value)} error={errors.description} />
      <AudienceField value={audience} onChange={setAudience} />
      {hidden && (
        <p className="text-sm text-ink-muted">
          To share it, first <Link to="/profile" className="font-medium text-forest underline underline-offset-4">make your profile public</Link>.
        </p>
      )}
      <ModalError error={save.error} show={Object.keys(errors).length === 0} />
      <ModalActions busy={save.isPending} disabled={hidden} submitLabel={existing ? 'Save changes' : 'Create collection'} />
    </form>
  )
}

/** Puts a post into collections of one's own. */
export function AddToListDialog({ postId, open, onOpenChange }: Toggle & { postId: string }) {
  return (
    <Modal open={open} onOpenChange={onOpenChange} title="Add to a collection" description="People see it there only if they could see it anyway.">
      <AddToList postId={postId} />
    </Modal>
  )
}

function AddToList({ postId }: { postId: string }) {
  const { data } = useSession()
  const lists = usePaged<ListSummary>(`/people/${data?.user?.id}/collections`)
  const [creating, setCreating] = useState(false)
  const [added, setAdded] = useState<ReadonlySet<string>>(new Set())
  const add = useCommunityMutation((id: string) => apiSend('POST', `${api}/collections/${id}/items`, { postId }))
  const put = (id: string) => add.mutate(id, { onSuccess: () => setAdded((now) => new Set(now).add(id)) })
  const items = itemsOf(lists.data?.pages)
  return (
    <div className="mt-5 space-y-4">
      {lists.isPending ? (
        <p className="text-sm text-ink-muted">Loading your collections…</p>
      ) : lists.isError ? (
        <FormMessage tone="error">{lists.error.message}</FormMessage>
      ) : items.length === 0 ? (
        <p className="text-ink-muted">You have no collections yet.</p>
      ) : (
        <ul aria-label="Your collections" className="max-h-72 divide-y divide-line overflow-y-auto rounded-md border border-line">
          {items.map((l) => (
            <li key={l.id}>
              <button type="button" disabled={add.isPending || added.has(l.id)} onClick={() => put(l.id)} className="flex w-full items-center justify-between gap-3 px-4 py-3 text-left hover:bg-surface">
                <span className="min-w-0 truncate text-ink">{l.title}</span>
                <span className="inline-flex shrink-0 items-center gap-1.5 text-sm text-ink-muted">
                  {add.isPending && add.variables === l.id ? <LoaderCircle className="size-4 animate-spin" aria-hidden /> : added.has(l.id) ? <Check className="size-4 text-forest" aria-hidden /> : <Plus className="size-4" aria-hidden />}
                  {added.has(l.id) ? 'Added' : 'Add'}
                </span>
              </button>
            </li>
          ))}
        </ul>
      )}
      {lists.hasNextPage && (
        <Button variant="ghost" size="sm" onClick={() => lists.fetchNextPage()}>
          Show more
        </Button>
      )}
      <ModalError error={add.error} show />
      <Button variant="secondary" onClick={() => setCreating(true)}>
        <Plus aria-hidden /> New collection
      </Button>
      <ListDialog open={creating} onOpenChange={setCreating} onSaved={put} />
    </div>
  )
}
