import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, CalendarDays, MapPin, Pencil, Trash2, Users, Share2 } from 'lucide-react'
import { lazy, Suspense, useEffect, useRef, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { ApiError, fieldErrors } from '@/lib/api'
import {
  daysBetween,
  forgetTrip,
  formatDateRange,
  localToday,
  maxTripDays,
  timeZoneOptions,
  tripApi,
  tripsKey,
  useTrip,
  useTripMutation,
  whenLine,
  type TripDetail,
  type TripStatus,
} from '@/lib/trips'
import { useLedger } from '@/lib/expenses'
import { otherNames, usePeople } from '@/lib/group'
import { useWatchTrip } from '@/lib/live'
import { cn } from '@/lib/utils'
import { StatusBadge } from './TripsPage'

const PlanTab = lazy(() => import('./PlanTab'))
const BookingsTab = lazy(() => import('./BookingsTab'))
const DocumentsTab = lazy(() => import('./DocumentsTab'))
const PackingTab = lazy(() => import('./PackingTab'))
const IdeasTab = lazy(() => import('./IdeasTab'))
const ChatTab = lazy(() => import('./ChatTab'))
const PeopleTab = lazy(() => import('./PeopleTab'))
const ExpensesTab = lazy(() => import('./ExpensesTab'))
const RemindersTab = lazy(() => import('./RemindersTab'))
const OutlookTab = lazy(() => import('./OutlookTab'))
const AssistantTab = lazy(() => import('./AssistantTab'))

const tabs = [
  { key: 'plan', label: 'Day by day' },
  { key: 'bookings', label: 'Stays & travel' },
  { key: 'outlook', label: 'Before you go' },
  { key: 'assistant', label: 'Assistant' },
  { key: 'documents', label: 'Documents' },
  { key: 'packing', label: 'Packing' },
  { key: 'reminders', label: 'Reminders' },
  { key: 'expenses', label: 'Expenses' },
  { key: 'ideas', label: 'Ideas' },
  { key: 'chat', label: 'Chat' },
  { key: 'people', label: 'People' },
] as const
type TabKey = (typeof tabs)[number]['key']

export function TripPage() {
  const { id = '' } = useParams()
  const trip = useTrip(id)

  return (
    <div className="mx-auto max-w-6xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/trips" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> My trips
      </Link>
      {trip.isPending ? (
        <div data-testid="trip-loading">
          <Skeleton className="h-12 w-2/3" />
          <Skeleton className="mt-3 h-5 w-1/3" />
          <Skeleton className="mt-10 h-64 w-full" />
        </div>
      ) : trip.isError ? (
        trip.error instanceof ApiError && trip.error.status === 404 ? (
          <EmptyState
            title="We couldn’t find that trip"
            action={
              <Button asChild>
                <Link to="/trips">Back to your trips</Link>
              </Button>
            }
          >
            It may have been deleted, you may no longer be on it, or the link may be wrong.
          </EmptyState>
        ) : (
          <LoadError title="This trip couldn’t be loaded" error={trip.error} onRetry={() => trip.refetch()} />
        )
      ) : (
        <TripView trip={trip.data} />
      )}
    </div>
  )
}

function TripView({ trip }: { trip: TripDetail }) {
  const [params, setParams] = useSearchParams()
  const tab: TabKey = tabs.some((t) => t.key === params.get('tab')) ? (params.get('tab') as TabKey) : 'plan'
  const canEdit = trip.role !== 'Viewer'
  const bar = useRef<HTMLElement>(null)
  useEffect(() => {
    // On a phone the tabs don't all fit: bring the chosen one into view, without moving the page itself.
    const link = bar.current?.querySelector<HTMLElement>('[aria-current]')
    if (bar.current && link) {
      const [box, at] = [bar.current.getBoundingClientRect(), link.getBoundingClientRect()]
      bar.current.scrollLeft += at.left + at.width / 2 - box.left - box.width / 2
    }
  }, [tab])
  const [today] = useState(() => localToday())
  const badge: Partial<Record<TabKey, string>> = {
    documents: trip.counts.documents ? String(trip.counts.documents) : undefined,
    packing: trip.counts.packingItems ? `${trip.counts.packed}/${trip.counts.packingItems}` : undefined,
    reminders: trip.counts.reminders ? String(trip.counts.reminders) : undefined,
    people: trip.people > 1 ? String(trip.people) : undefined,
  }

  return (
    <>
      <header className="flex flex-col gap-5 border-b border-line pb-8 lg:flex-row lg:items-start lg:justify-between">
        <div className="min-w-0">
          <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{trip.title}</h1>
          <p className="mt-3 flex flex-wrap items-center gap-x-4 gap-y-2 text-ink-muted">
            <span className="inline-flex items-center gap-1.5">
              <CalendarDays className="size-4" aria-hidden />
              {formatDateRange(trip.startDate, trip.endDate)}
            </span>
            <span className={cn('font-medium', trip.phase === 'ongoing' && trip.status !== 'Cancelled' ? 'text-forest' : 'text-ink')}>{whenLine(trip, today)}</span>
            <StatusBadge status={trip.status} />
          </p>
          {trip.people > 1 && <HereNow tripId={trip.id} />}
          {trip.stops.length > 0 && (
            <p className="mt-2 flex items-start gap-1.5 text-ink-muted">
              <MapPin className="mt-1 size-4 shrink-0" aria-hidden />
              <span>{trip.stops.map((s) => s.name).join(' → ')}</span>
            </p>
          )}
          {trip.notes && <p className="mt-3 max-w-2xl whitespace-pre-line text-ink">{trip.notes}</p>}
        </div>
        {canEdit && (
          <div className="flex shrink-0 flex-wrap gap-2">
            {trip.role === 'Owner' && (
              <Button asChild variant="secondary">
                <Link to={`/posts/new?kind=itinerary&trip=${trip.id}`}>
                  <Share2 aria-hidden /> Share as itinerary
                </Link>
              </Button>
            )}
            <EditTripDialog trip={trip} />
            {trip.role === 'Owner' && <DeleteTripDialog trip={trip} />}
          </div>
        )}
      </header>

      <nav ref={bar} aria-label="Trip sections" className="mt-6 -mx-5 overflow-x-auto px-5 sm:mx-0 sm:px-0">
        <ul className="flex min-w-max gap-1 border-b border-line">
          {tabs.map((t) => (
            <li key={t.key}>
              <Link
                to={t.key === 'plan' ? `/trips/${trip.id}` : `/trips/${trip.id}?tab=${t.key}`}
                aria-current={tab === t.key ? 'page' : undefined}
                onClick={(e) => {
                  e.preventDefault()
                  setParams(t.key === 'plan' ? {} : { tab: t.key }, { replace: true })
                }}
                className={cn(
                  '-mb-px flex items-center gap-2 border-b-2 px-4 py-2.5 text-sm font-medium whitespace-nowrap transition-colors',
                  tab === t.key ? 'border-forest text-ink' : 'border-transparent text-ink-muted hover:text-ink',
                )}
              >
                {t.label}
                {badge[t.key] && <span className="rounded-full bg-surface px-1.5 text-xs text-ink-muted tabular-nums">{badge[t.key]}</span>}
              </Link>
            </li>
          ))}
        </ul>
      </nav>

      <section aria-label={tabs.find((t) => t.key === tab)?.label} className="mt-8">
        <Suspense fallback={<Skeleton className="h-64 w-full" />}>
          {tab === 'plan' && <PlanTab trip={trip} canEdit={canEdit} />}
          {tab === 'bookings' && <BookingsTab trip={trip} canEdit={canEdit} />}
          {tab === 'outlook' && <OutlookTab trip={trip} />}
          {tab === 'assistant' && <AssistantTab trip={trip} />}
          {tab === 'documents' && <DocumentsTab trip={trip} canEdit={canEdit} />}
          {tab === 'packing' && <PackingTab trip={trip} canEdit={canEdit} />}
          {tab === 'expenses' && <ExpensesTab trip={trip} />}
          {tab === 'ideas' && <IdeasTab trip={trip} canEdit={canEdit} />}
          {tab === 'chat' && <ChatTab trip={trip} />}
          {tab === 'people' && <PeopleTab trip={trip} />}
          {tab === 'reminders' && <RemindersTab trip={trip} />}
        </Suspense>
      </section>
    </>
  )
}

/** Who else has this trip open right now. Announced politely, so it never interrupts. */
function HereNow({ tripId }: { tripId: string }) {
  const present = useWatchTrip(tripId)
  const people = usePeople(tripId)
  const others = otherNames(people.data?.members ?? [], present)
  return (
    <p role="status" className="mt-2 flex items-center gap-1.5 text-sm text-ink-muted">
      {others && (
        <>
          <Users className="size-4 shrink-0 text-forest" aria-hidden />
          Here now: {others}
        </>
      )}
    </p>
  )
}

function EditTripDialog({ trip }: { trip: TripDetail }) {
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(() => fromTrip(trip))
  const [zones] = useState(() => timeZoneOptions(trip.timeZone))
  const save = useTripMutation(() => tripApi(trip.id).send('PUT', '', { ...form, notes: form.notes || null }))
  const errors = save.isError ? fieldErrors(save.error) : {}
  const conflict = save.error instanceof ApiError && save.error.problem?.errorCode === 'trips.changed'
  const length = daysBetween(form.startDate, form.endDate) + 1
  const lengthError = length < 1 ? 'The trip ends before it starts.' : length > maxTripDays ? `A trip can be up to ${maxTripDays} days long.` : undefined
  const sameLength = length === trip.days.length && form.startDate !== trip.startDate
  const set = (patch: Partial<typeof form>) => setForm((f) => ({ ...f, ...patch }))

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(fromTrip(trip))
          save.reset()
        }
      }}
      trigger={
        <Button variant="secondary">
          <Pencil aria-hidden /> Edit trip
        </Button>
      }
      title="Edit trip"
      srDescription="Change the trip’s name, dates, status and settings."
      wide
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          if (!lengthError) save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <TextField label="Trip name" value={form.title} onChange={(e) => set({ title: e.target.value })} maxLength={120} required error={errors.title} />
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="First day" type="date" value={form.startDate} onChange={(e) => set({ startDate: e.target.value })} required error={errors.startDate} />
          <TextField label="Last day" type="date" value={form.endDate} min={form.startDate} onChange={(e) => set({ endDate: e.target.value })} required error={errors.endDate ?? lengthError} />
        </div>
        {sameLength && <p className="text-sm text-ink-muted">Same length, new dates: every day’s plan moves with the trip.</p>}
        <SelectField label="Status" value={form.status} onChange={(e) => set({ status: e.target.value as TripStatus })} error={errors.status}>
          <option value="Planning">Planning</option>
          <option value="Booked">Booked</option>
          <option value="Cancelled">Cancelled</option>
        </SelectField>
        <div className="grid gap-4 sm:grid-cols-2">
          <SelectField label="Time zone" value={form.timeZone} onChange={(e) => set({ timeZone: e.target.value })} error={errors.timeZone}>
            {zones.map((z) => (
              <option key={z} value={z}>
                {z.replaceAll('_', ' ')}
              </option>
            ))}
          </SelectField>
          <TextField label="Currency" value={form.currency} onChange={(e) => set({ currency: e.target.value.toUpperCase().slice(0, 3) })} maxLength={3} error={errors.currency} />
        </div>
        <TextArea label="Notes" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={4000} rows={3} error={errors.notes} />
        {conflict ? (
          <FormMessage tone="error">
            {save.error?.message}{' '}
            <button type="button" className="font-medium underline" onClick={() => queryClient.invalidateQueries({ queryKey: tripsKey }).then(() => setOpen(false))}>
              Reload the trip
            </button>
          </FormMessage>
        ) : (
          <ModalError error={save.error} show={Object.keys(errors).length === 0} />
        )}
        <ModalActions busy={save.isPending} submitLabel="Save changes" disabled={!form.title.trim() || !!lengthError} />
      </form>
    </Modal>
  )
}

const fromTrip = (t: TripDetail) => ({ title: t.title, startDate: t.startDate, endDate: t.endDate, timeZone: t.timeZone, currency: t.currency, status: t.status, notes: t.notes ?? '', version: t.version })

function DeleteTripDialog({ trip }: { trip: TripDetail }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  // Not useTripMutation: refreshing this trip's own page after it is gone would only fetch a 404.
  const del = useMutation({
    mutationFn: () => tripApi(trip.id).send('DELETE', ''),
    onSuccess: async () => {
      navigate('/trips', { replace: true })
      await forgetTrip(queryClient, trip.id)
    },
  })
  const ledger = useLedger(trip.id, open)
  const plans = trip.days.reduce((n, d) => n + d.activities.length, 0)
  const parts = [
    plans && `${plans} ${plans === 1 ? 'plan' : 'plans'}`,
    trip.stays.length + trip.transport.length && 'its bookings',
    trip.counts.documents && `${trip.counts.documents} ${trip.counts.documents === 1 ? 'document' : 'documents'}`,
    trip.counts.packingItems && 'the packing list',
    trip.counts.reminders && 'its reminders',
    ledger.data && (ledger.data.expenses.length || ledger.data.settlements.length) && 'its expenses and who owes what',
  ].filter(Boolean)

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        del.reset()
      }}
      trigger={
        <Button variant="secondary">
          <Trash2 aria-hidden /> Delete
        </Button>
      }
      title={`Delete “${trip.title}”?`}
      description={`This can’t be undone. ${parts.length ? `It also deletes ${parts.join(', ')}.` : ledger.data ? 'The trip has nothing else on it yet.' : 'It also deletes everything on the trip.'}${trip.people > 1 ? ' Everyone else loses the trip too, with the files they added.' : ''}`}
    >
      <form
        className="mt-6"
        onSubmit={(e) => {
          e.preventDefault()
          del.mutate()
        }}
      >
        <ModalError error={del.error} show />
        <ModalActions busy={del.isPending} submitLabel="Delete trip" danger />
      </form>
    </Modal>
  )
}
