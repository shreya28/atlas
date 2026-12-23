import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, BadgeCheck, Clock, LoaderCircle, Luggage, MapPin, Trash2, Undo2 } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { LoadError } from '@/components/destinations/States'
import { FormMessage } from '@/components/forms/fields'
import { ItemDialog } from '@/components/planner/ItemDialog'
import { PlanChat } from '@/components/planner/PlanChat'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { apiSend } from '@/lib/api'
import { describeChange, describeStep, planUrl, plannerKey, useEditPlan, usePlan, usePlanChange, type Plan, type PlanDay, type PlanItem } from '@/lib/planner'
import { activityKinds, deviceTimeZone, formatDateRange, formatDayHeading, formatMoney, shortTime, tripsKey } from '@/lib/trips'

export function PlanPage() {
  const { id = '' } = useParams()
  const plan = usePlan(id)
  return (
    <div className="mx-auto max-w-6xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/planner" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Trip planner
      </Link>
      {plan.isPending ? (
        <div role="status" aria-label="Loading your plan" className="space-y-4">
          <Skeleton className="h-12 w-2/3" />
          <Skeleton className="h-64 w-full" />
        </div>
      ) : plan.isError ? (
        <LoadError title="This plan couldn’t be loaded" error={plan.error} onRetry={() => plan.refetch()} />
      ) : (
        <PlanView plan={plan.data} />
      )}
    </div>
  )
}

function PlanView({ plan }: { plan: Plan }) {
  const overBudget = plan.budget != null && plan.estimatedTotal > plan.budget
  const first = plan.days[0].date
  const last = plan.days[plan.days.length - 1].date
  return (
    <>
      <header className="flex flex-col gap-5 lg:flex-row lg:items-start lg:justify-between">
        <div className="max-w-2xl">
          <h1 className="font-display text-display-md text-ink">
            {plan.days.length} {plan.days.length === 1 ? 'day' : 'days'} in {plan.place}
          </h1>
          <p className="mt-2 text-ink-muted">
            {formatDateRange(first, last)}, {plan.travellers} {plan.travellers === 1 ? 'traveller' : 'travellers'}
          </p>
          {plan.summary && <p className="mt-3 text-lg text-ink">{plan.summary}</p>}
          {plan.estimatedTotal > 0 && (
            <p className="mt-3 text-ink-muted">
              Rough estimate <span className="font-medium text-ink">{formatMoney(plan.estimatedTotal, plan.currency)}</span> for the whole group
              {plan.budget != null && (
                <span className={overBudget ? 'font-medium text-danger' : undefined}>
                  , {overBudget ? 'over' : 'within'} your budget of {formatMoney(plan.budget, plan.currency)}
                </span>
              )}
              . Flights and stays not included.
            </p>
          )}
        </div>
        <SaveAndDelete plan={plan} />
      </header>

      <p className="mt-6 rounded-md border border-line-strong bg-raised px-4 py-3 text-sm text-ink">
        {plan.usesAi ? 'AI suggested this plan, and it can be wrong. ' : 'This plan was built from the Atlas catalogue, without AI. '}
        Check opening times, prices and entry rules before you book.{' '}
        <span className="inline-flex items-center gap-1 align-bottom">
          <BadgeCheck className="size-4 text-forest" aria-hidden /> marks sights in our catalogue.
        </span>
      </p>

      {plan.steps.length > 0 && (
        <details className="mt-3 text-sm text-ink-muted">
          <summary className="cursor-pointer font-medium text-ink">How the first version was made</summary>
          <ol className="mt-2 list-decimal space-y-1 pl-5">
            {plan.steps.map((s) => ({ name: s.name, text: describeStep(s) })).filter((s) => s.text).map((s) => (
              <li key={s.name}>{s.text}</li>
            ))}
          </ol>
        </details>
      )}

      <div className="mt-8 grid gap-10 xl:grid-cols-[minmax(0,1fr)_22rem]">
        <div>
          <Changes plan={plan} />
          <ol aria-label="Days" className="space-y-6">
            {plan.days.map((day) => (
              <li key={day.number}>
                <DayCard plan={plan} day={day} />
              </li>
            ))}
          </ol>
        </div>
        {/* Above the days in one column, so asking for a change needs no scrolling past every day. */}
        <aside className="order-first xl:order-none">
          <div className="xl:sticky xl:top-24">
            <PlanChat plan={plan} />
          </div>
        </aside>
      </div>
    </>
  )
}

/** Exactly what the last change did, whoever made it, with the way back. */
function Changes({ plan }: { plan: Plan }) {
  const undo = usePlanChange(() => apiSend<Plan>('POST', planUrl(plan, '/undo'), { revision: plan.revision }))
  return (
    <>
      <div role="status">
        {plan.changes.length > 0 && (
          <section aria-label="Latest changes" className="mb-6 flex flex-col gap-3 rounded-lg border border-forest/30 bg-sage-wash p-5 sm:flex-row sm:items-start sm:justify-between">
            <div className="min-w-0">
              <h2 className="font-medium text-ink">What just changed</h2>
              <ul className="mt-1.5 space-y-1 text-sm text-ink [overflow-wrap:anywhere]">
                {plan.changes.map((c) => (
                  <li key={`${c.type}-${c.itemId ?? c.day}`}>{describeChange(c)}</li>
                ))}
              </ul>
            </div>
            {plan.canUndo && (
              <Button variant="secondary" size="sm" className="shrink-0 self-start" disabled={undo.isPending} onClick={() => undo.mutate(undefined)}>
                {undo.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Undo2 aria-hidden />} Undo
              </Button>
            )}
          </section>
        )}
      </div>
      {undo.isError && (
        <div className="mb-6">
          <FormMessage tone="error">{undo.error.message}</FormMessage>
        </div>
      )}
    </>
  )
}

const tags = { added: 'New', changed: 'Changed', moved: 'Moved here' } as const

function DayCard({ plan, day }: { plan: Plan; day: PlanDay }) {
  const edit = useEditPlan(plan)
  return (
    <article aria-label={`Day ${day.number}, ${formatDayHeading(day.date)}`} className="rounded-lg border border-line bg-raised">
      <header className="flex items-start justify-between gap-3 border-b border-line px-5 py-4">
        <h2 className="min-w-0 font-medium text-ink">
          <span className="text-forest">Day {day.number}</span>, <span className="text-ink-muted">{formatDayHeading(day.date)}</span>
          {day.title && <span className="block font-display text-xl [overflow-wrap:anywhere]">{day.title}</span>}
        </h2>
        <ItemDialog plan={plan} day={day.number} disabled={edit.isPending} />
      </header>
      {day.items.length === 0 ? (
        <p className="px-5 py-4 text-sm text-ink-muted">Nothing planned. Add something, or keep the day free.</p>
      ) : (
        <ol aria-label={`Plans for day ${day.number}`} className="divide-y divide-line">
          {day.items.map((item) => {
            const change = plan.changes.find((c) => c.itemId === item.id)
            return (
              <li key={item.id} className="flex flex-col gap-2 px-5 py-3 sm:flex-row sm:items-start sm:justify-between">
                <ItemSummary item={item} currency={plan.currency} tag={change && change.type in tags ? tags[change.type as keyof typeof tags] : undefined} />
                <div className="flex shrink-0 gap-0.5 self-end sm:self-start">
                  <ItemDialog plan={plan} day={day.number} item={item} disabled={edit.isPending} />
                  <Button variant="ghost" size="icon" aria-label={`Remove ${item.title}`} title="Remove" disabled={edit.isPending} onClick={() => edit.mutate({ op: 'remove', itemId: item.id })}>
                    {edit.isPending && edit.variables.itemId === item.id ? <LoaderCircle className="animate-spin" aria-hidden /> : <Trash2 aria-hidden />}
                  </Button>
                </div>
              </li>
            )
          })}
        </ol>
      )}
      {edit.isError && (
        <div className="px-5 pb-4">
          <FormMessage tone="error">{edit.error.message}</FormMessage>
        </div>
      )}
    </article>
  )
}

function ItemSummary({ item, currency, tag }: { item: PlanItem; currency: string; tag?: string }) {
  const start = shortTime(item.startTime)
  const end = shortTime(item.endTime)
  return (
    <div className="min-w-0">
      <p className="font-medium text-ink [overflow-wrap:anywhere]">
        {item.title}
        {item.verified && (
          <>
            <BadgeCheck className="ml-1.5 inline size-4 align-text-bottom text-forest" aria-hidden />
            <span className="sr-only"> (in the Atlas catalogue)</span>
          </>
        )}
        {tag && <span className="ml-2 rounded-full border border-forest/30 bg-sage-wash px-2 py-0.5 text-xs font-medium text-forest">{tag}</span>}
      </p>
      <p className="mt-0.5 flex flex-wrap gap-x-3 gap-y-0.5 text-sm text-ink-muted">
        <span>{activityKinds[item.kind]}</span>
        {start && (
          <span className="inline-flex items-center gap-1">
            <Clock className="size-3.5" aria-hidden />
            {end ? `${start}–${end}` : start}
          </span>
        )}
        {item.place && item.place !== item.title && (
          <span className="inline-flex items-center gap-1">
            <MapPin className="size-3.5" aria-hidden />
            {item.place}
          </span>
        )}
        {item.estimatedCost != null && <span>{item.estimatedCost === 0 ? 'Free' : `About ${formatMoney(item.estimatedCost, currency)}`}</span>}
      </p>
      {item.notes && <p className="mt-1 text-sm text-ink-muted [overflow-wrap:anywhere]">{item.notes}</p>}
    </div>
  )
}

function SaveAndDelete({ plan }: { plan: Plan }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const [deleting, setDeleting] = useState(false)
  const save = useMutation({
    mutationFn: () => apiSend<{ tripId: string }>('POST', planUrl(plan, '/trip'), { revision: plan.revision, timeZone: deviceTimeZone() }),
    onSuccess: async ({ tripId }) => {
      navigate(`/trips/${tripId}`)
      await Promise.all([queryClient.invalidateQueries({ queryKey: tripsKey }), queryClient.invalidateQueries({ queryKey: plannerKey })])
    },
  })
  const remove = useMutation({
    mutationFn: () => apiSend('DELETE', planUrl(plan)),
    onSuccess: async () => {
      navigate('/planner', { replace: true })
      queryClient.removeQueries({ queryKey: [...plannerKey, 'plan', plan.id] })
      await queryClient.invalidateQueries({ queryKey: [...plannerKey, 'plans'] })
    },
  })

  return (
    <div className="shrink-0 lg:max-w-xs">
      <div className="flex flex-wrap gap-2 lg:justify-end">
        {plan.tripId && (
          <Button asChild variant={plan.tripIsCurrent ? 'primary' : 'secondary'}>
            <Link to={`/trips/${plan.tripId}`}>
              <Luggage aria-hidden /> Open the trip
            </Link>
          </Button>
        )}
        {!plan.tripIsCurrent && (
          <Button onClick={() => save.mutate()} disabled={save.isPending}>
            {save.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Luggage aria-hidden />}
            {plan.tripId ? 'Save as a new trip' : 'Save to My trips'}
          </Button>
        )}
        <Modal
          open={deleting}
          onOpenChange={(o) => {
            setDeleting(o)
            if (o) remove.reset()
          }}
          trigger={
            <Button variant="ghost" size="icon" aria-label="Delete this plan" title="Delete">
              <Trash2 aria-hidden />
            </Button>
          }
          title="Delete this plan?"
          description="The plan and its chat are removed for good. A trip you saved from it stays in My trips."
        >
          <form
            className="mt-4 space-y-4"
            onSubmit={(e) => {
              e.preventDefault()
              remove.mutate()
            }}
          >
            <ModalError error={remove.error} show={remove.isError} />
            <ModalActions busy={remove.isPending} submitLabel="Delete plan" danger />
          </form>
        </Modal>
      </div>
      {save.isError && (
        <div className="mt-3">
          <FormMessage tone="error">{save.error.message}</FormMessage>
        </div>
      )}
    </div>
  )
}
