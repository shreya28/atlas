import { CalendarPlus, Lightbulb, MapPin, Plus, ThumbsDown, ThumbsUp, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { fieldErrors } from '@/lib/api'
import { useIdeas, type Idea } from '@/lib/group'
import { activityKinds, formatDayHeading, tripApi, useTripMutation, type ActivityKind, type TripDetail } from '@/lib/trips'
import { cn } from '@/lib/utils'

export default function IdeasTab({ trip, canEdit }: { trip: TripDetail; canEdit: boolean }) {
  const ideas = useIdeas(trip.id)

  return (
    <div className="max-w-3xl">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div>
          <h2 className="font-display text-display-sm text-ink">Ideas</h2>
          <p className="mt-2 max-w-xl text-ink-muted">Suggest things to do and vote on them. Anyone who can edit the trip can put an idea on a day.</p>
        </div>
        <SuggestDialog trip={trip} />
      </div>
      <div className="mt-6">
        {ideas.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : ideas.isError ? (
          <LoadError title="The ideas couldn’t be loaded" error={ideas.error} onRetry={() => ideas.refetch()} />
        ) : ideas.data.length === 0 ? (
          <EmptyState icon={<Lightbulb className="size-6 text-forest" aria-hidden />} title="No ideas yet">
            Suggest a walk, a meal or a place, and see what the others think.
          </EmptyState>
        ) : (
          <ul aria-label="Ideas" className="divide-y divide-line rounded-lg border border-line bg-raised">
            {ideas.data.map((i) => (
              <IdeaRow key={i.id} trip={trip} idea={i} canEdit={canEdit} />
            ))}
          </ul>
        )}
      </div>
    </div>
  )
}

function IdeaRow({ trip, idea, canEdit }: { trip: TripDetail; idea: Idea; canEdit: boolean }) {
  const vote = useTripMutation((value: number) => tripApi(trip.id).send('PUT', `/ideas/${idea.id}/vote`, { value }))
  const remove = useTripMutation(() => tripApi(trip.id).send('DELETE', `/ideas/${idea.id}`))
  const error = vote.error ?? remove.error

  const voteButton = (value: 1 | -1, count: number) => {
    const Icon = value === 1 ? ThumbsUp : ThumbsDown
    const mine = idea.myVote === value
    return (
      <Button
        variant="secondary"
        size="sm"
        aria-pressed={mine}
        aria-label={`Vote ${value === 1 ? 'for' : 'against'} ${idea.title}, ${count} so far`}
        disabled={idea.plannedOn !== null || vote.isPending}
        onClick={() => vote.mutate(mine ? 0 : value)}
        className={cn('tabular-nums', mine && 'border-forest bg-sage-wash text-forest')}
      >
        <Icon aria-hidden /> {count}
      </Button>
    )
  }

  return (
    <li className="px-5 py-4">
      <div className="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0">
          <p className="font-medium text-ink [overflow-wrap:anywhere]">{idea.title}</p>
          <p className="mt-0.5 flex flex-wrap gap-x-3 gap-y-0.5 text-sm text-ink-muted">
            <span>{activityKinds[idea.kind]}</span>
            {idea.place && (
              <span className="inline-flex items-center gap-1">
                <MapPin className="size-3.5" aria-hidden />
                {idea.place}
              </span>
            )}
            <span>Suggested by {idea.isMine ? 'you' : idea.suggestedBy}</span>
          </p>
          {idea.notes && <p className="mt-1 text-sm whitespace-pre-line text-ink-muted [overflow-wrap:anywhere]">{idea.notes}</p>}
          {idea.plannedOn && <p className="mt-1 text-sm font-medium text-forest">On the plan for {formatDayHeading(idea.plannedOn)}</p>}
        </div>
        <div className="flex shrink-0 flex-wrap items-center gap-1.5">
          {voteButton(1, idea.for)}
          {voteButton(-1, idea.against)}
          {canEdit && !idea.plannedOn && <PlanDialog trip={trip} idea={idea} />}
          {(idea.isMine || trip.role === 'Owner') && (
            <Button variant="ghost" size="icon" aria-label={`Delete the idea ${idea.title}`} title="Delete" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}>
              <Trash2 aria-hidden />
            </Button>
          )}
        </div>
      </div>
      {error && (
        <div className="mt-3">
          <FormMessage tone="error">{error.message}</FormMessage>
        </div>
      )}
    </li>
  )
}

function PlanDialog({ trip, idea }: { trip: TripDetail; idea: Idea }) {
  const [open, setOpen] = useState(false)
  const [date, setDate] = useState(trip.startDate)
  const plan = useTripMutation(() => tripApi(trip.id).send('POST', `/ideas/${idea.id}/plan`, { date }))
  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        plan.reset()
      }}
      trigger={
        <Button variant="ghost" size="sm" aria-label={`Put ${idea.title} on the plan`}>
          <CalendarPlus aria-hidden /> Add to plan
        </Button>
      }
      title={`Put “${idea.title}” on the plan`}
      srDescription="Choose the day. It goes at the end of that day’s list."
    >
      <form
        className="mt-4 space-y-4"
        onSubmit={(e) => {
          e.preventDefault()
          plan.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <SelectField label="Day" value={date} onChange={(e) => setDate(e.target.value)} hint="It goes at the end of that day’s list. You can add a time there.">
          {trip.days.map((d) => (
            <option key={d.id} value={d.date}>
              Day {d.number}, {formatDayHeading(d.date)}
            </option>
          ))}
        </SelectField>
        <ModalError error={plan.error} show />
        <ModalActions busy={plan.isPending} submitLabel="Add to plan" />
      </form>
    </Modal>
  )
}

const blank = { title: '', kind: 'experience' as ActivityKind, place: '', notes: '' }

function SuggestDialog({ trip }: { trip: TripDetail }) {
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(blank)
  const set = (patch: Partial<typeof blank>) => setForm((f) => ({ ...f, ...patch }))
  const save = useTripMutation(() => tripApi(trip.id).send('POST', '/ideas', { ...form, place: form.place || null, notes: form.notes || null }))
  const errors = save.isError ? fieldErrors(save.error) : {}
  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(blank)
          save.reset()
        }
      }}
      trigger={
        <Button variant="secondary">
          <Plus aria-hidden /> Suggest an idea
        </Button>
      }
      title="Suggest an idea"
      srDescription="Everyone on the trip can see it and vote."
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <TextField label="What" value={form.title} onChange={(e) => set({ title: e.target.value })} maxLength={120} required placeholder="Kayaking at sunrise" error={errors.title} />
        <SelectField label="Kind" value={form.kind} onChange={(e) => set({ kind: e.target.value as ActivityKind })} error={errors.kind}>
          {Object.entries(activityKinds).map(([k, label]) => (
            <option key={k} value={k}>
              {label}
            </option>
          ))}
        </SelectField>
        <TextField label="Where" value={form.place} onChange={(e) => set({ place: e.target.value })} maxLength={200} hint="Optional" error={errors.place} />
        <TextArea label="Why it’s worth it" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={1000} rows={2} hint="Optional" error={errors.notes} />
        <ModalError error={save.error} show={Object.keys(errors).length === 0} />
        <ModalActions busy={save.isPending} submitLabel="Suggest" disabled={!form.title.trim()} />
      </form>
    </Modal>
  )
}
