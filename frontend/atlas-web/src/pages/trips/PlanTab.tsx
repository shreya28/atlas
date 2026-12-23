import { ArrowDown, ArrowUp, BedDouble, Clock, LoaderCircle, MapPin, Pencil, Plus, TrainFront, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { PlacePicker } from '@/components/trips/PlacePicker'
import { Button } from '@/components/ui/button'
import { fieldErrors } from '@/lib/api'
import {
  activityKinds,
  formatDayHeading,
  formatLongDate,
  formatMoney,
  moved,
  shortTime,
  transportModes,
  tripApi,
  useTripMutation,
  type Activity,
  type ActivityKind,
  type TripDay,
  type TripDetail,
} from '@/lib/trips'

export default function PlanTab({ trip, canEdit }: { trip: TripDetail; canEdit: boolean }) {
  const plans = trip.days.reduce((n, d) => n + d.activities.length, 0)
  return (
    <div className="grid gap-10 xl:grid-cols-[minmax(0,1fr)_18rem]">
      <div>
        <div className="flex flex-wrap items-baseline justify-between gap-2">
          <h2 className="font-display text-display-sm text-ink">Day by day</h2>
          {trip.estimatedTotal > 0 && (
            <p className="text-sm text-ink-muted">
              Estimated cost of plans: <span className="font-medium text-ink">{formatMoney(trip.estimatedTotal, trip.currency)}</span>
            </p>
          )}
        </div>
        {plans === 0 && canEdit && <p className="mt-2 text-ink-muted">Nothing planned yet. Add what you’d like to do on each day; times and costs are optional.</p>}
        <ol aria-label="Days" className="mt-6 space-y-6">
          {trip.days.map((day) => (
            <li key={day.id}>
              <DayCard trip={trip} day={day} canEdit={canEdit} />
            </li>
          ))}
        </ol>
      </div>
      {/* Above the days in one column, so places can be added without scrolling past every day. */}
      <aside className="order-first xl:order-none">
        <RouteSection trip={trip} canEdit={canEdit} />
      </aside>
    </div>
  )
}

function DayCard({ trip, day, canEdit }: { trip: TripDetail; day: TripDay; canEdit: boolean }) {
  const reorder = useTripMutation((ids: string[]) => tripApi(trip.id).send('PUT', `/days/${day.date}/order`, { ids }))
  const remove = useTripMutation((id: string) => tripApi(trip.id).send('DELETE', `/activities/${id}`))
  const sleeping = trip.stays.filter((s) => s.checkIn <= day.date && day.date < s.checkOut)
  const journeys = trip.transport.filter((l) => l.departLocal.slice(0, 10) === day.date)
  const heading = `Day ${day.number}, ${formatDayHeading(day.date)}`

  return (
    <article aria-label={heading} className="rounded-lg border border-line bg-raised">
      <header className="flex flex-wrap items-start justify-between gap-3 border-b border-line px-5 py-4">
        <div className="min-w-0">
          <h3 className="font-medium text-ink">
            <span className="text-forest">Day {day.number}</span> <span className="text-ink-muted">· {formatDayHeading(day.date)}</span>
            {day.title && <span className="block font-display text-xl [overflow-wrap:anywhere]">{day.title}</span>}
          </h3>
          {day.notes && <p className="mt-1 text-sm whitespace-pre-line text-ink-muted">{day.notes}</p>}
        </div>
        {canEdit && (
          <div className="flex gap-1">
            <DayDialog trip={trip} day={day} />
            <ActivityDialog trip={trip} date={day.date} />
          </div>
        )}
      </header>

      {(journeys.length > 0 || sleeping.length > 0) && (
        <ul aria-label={`Bookings on day ${day.number}`} className="space-y-1 border-b border-line bg-surface/50 px-5 py-3 text-sm text-ink-muted">
          {journeys.map((l) => (
            <li key={l.id} className="flex items-center gap-2">
              <TrainFront className="size-4 shrink-0" aria-hidden />
              <span>
                {transportModes[l.mode]} {l.fromPlace} → {l.toPlace}, {l.departLocal.slice(11, 16)}
              </span>
            </li>
          ))}
          {sleeping.map((s) => (
            <li key={s.id} className="flex items-center gap-2">
              <BedDouble className="size-4 shrink-0" aria-hidden />
              <span>Night at {s.name}</span>
            </li>
          ))}
        </ul>
      )}

      {day.activities.length === 0 ? (
        <p className="px-5 py-4 text-sm text-ink-faint">Nothing planned.</p>
      ) : (
        <ol aria-label={`Plans for day ${day.number}`} className="divide-y divide-line">
          {day.activities.map((a, i) => (
            <li key={a.id} className="flex flex-col gap-2 px-5 py-3 sm:flex-row sm:items-start sm:justify-between">
              <ActivitySummary activity={a} currency={trip.currency} />
              {canEdit && (
                <div className="flex shrink-0 gap-0.5 self-end sm:self-start">
                  <Button
                    variant="ghost"
                    size="icon"
                    aria-label={`Move ${a.title} earlier`}
                    title="Move earlier"
                    disabled={i === 0 || reorder.isPending}
                    onClick={() => reorder.mutate(moved(day.activities, a.id, -1))}
                  >
                    <ArrowUp aria-hidden />
                  </Button>
                  <Button
                    variant="ghost"
                    size="icon"
                    aria-label={`Move ${a.title} later`}
                    title="Move later"
                    disabled={i === day.activities.length - 1 || reorder.isPending}
                    onClick={() => reorder.mutate(moved(day.activities, a.id, 1))}
                  >
                    <ArrowDown aria-hidden />
                  </Button>
                  <ActivityDialog trip={trip} date={day.date} activity={a} />
                  <Button variant="ghost" size="icon" aria-label={`Delete ${a.title}`} title="Delete" disabled={remove.isPending} onClick={() => remove.mutate(a.id)}>
                    {remove.isPending && remove.variables === a.id ? <LoaderCircle className="animate-spin" aria-hidden /> : <Trash2 aria-hidden />}
                  </Button>
                </div>
              )}
            </li>
          ))}
        </ol>
      )}
      {(reorder.isError || remove.isError) && (
        <div className="px-5 pb-4">
          <FormMessage tone="error">{(reorder.error ?? remove.error)?.message}</FormMessage>
        </div>
      )}
    </article>
  )
}

function ActivitySummary({ activity: a, currency }: { activity: Activity; currency: string }) {
  const start = shortTime(a.startTime)
  const end = shortTime(a.endTime)
  return (
    <div className="min-w-0">
      <p className="font-medium text-ink [overflow-wrap:anywhere]">{a.title}</p>
      <p className="mt-0.5 flex flex-wrap gap-x-3 gap-y-0.5 text-sm text-ink-muted">
        <span>{activityKinds[a.kind]}</span>
        {start && (
          <span className="inline-flex items-center gap-1">
            <Clock className="size-3.5" aria-hidden />
            {end ? `${start}–${end}` : start}
          </span>
        )}
        {a.place && (
          <span className="inline-flex items-center gap-1">
            <MapPin className="size-3.5" aria-hidden />
            {a.place}
          </span>
        )}
        {a.estimatedCost != null && <span>{formatMoney(a.estimatedCost, currency)}</span>}
        {a.bookingReference && <span>Ref. {a.bookingReference}</span>}
      </p>
      {a.notes && <p className="mt-1 text-sm whitespace-pre-line text-ink-muted">{a.notes}</p>}
    </div>
  )
}

type ActivityForm = { date: string; title: string; kind: ActivityKind; startTime: string; endTime: string; place: string; estimatedCost: string; bookingReference: string; notes: string; version: number | null }

const blank = (date: string): ActivityForm => ({ date, title: '', kind: 'sight', startTime: '', endTime: '', place: '', estimatedCost: '', bookingReference: '', notes: '', version: null })
const fromActivity = (date: string, a: Activity): ActivityForm => ({
  date,
  title: a.title,
  kind: a.kind,
  startTime: shortTime(a.startTime) ?? '',
  endTime: shortTime(a.endTime) ?? '',
  place: a.place ?? '',
  estimatedCost: a.estimatedCost == null ? '' : String(a.estimatedCost),
  bookingReference: a.bookingReference ?? '',
  notes: a.notes ?? '',
  // The version that was on screen when the window opened. A live refresh behind it must not make an old edit look new.
  version: a.version,
})

function ActivityDialog({ trip, date, activity }: { trip: TripDetail; date: string; activity?: Activity }) {
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState<ActivityForm>(() => (activity ? fromActivity(date, activity) : blank(date)))
  const set = (patch: Partial<ActivityForm>) => setForm((f) => ({ ...f, ...patch }))
  const save = useTripMutation(() => {
    const body = {
      date: form.date,
      title: form.title,
      kind: form.kind,
      startTime: form.startTime ? `${form.startTime}:00` : null,
      endTime: form.endTime ? `${form.endTime}:00` : null,
      place: form.place || null,
      estimatedCost: form.estimatedCost === '' ? null : Number(form.estimatedCost),
      bookingReference: form.bookingReference || null,
      notes: form.notes || null,
      version: form.version,
    }
    return activity ? tripApi(trip.id).send('PUT', `/activities/${activity.id}`, body) : tripApi(trip.id).send('POST', '/activities', body)
  })
  const errors = save.isError ? fieldErrors(save.error) : {}

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(activity ? fromActivity(date, activity) : blank(date))
          save.reset()
        }
      }}
      trigger={
        activity ? (
          <Button variant="ghost" size="icon" aria-label={`Edit ${activity.title}`} title="Edit">
            <Pencil aria-hidden />
          </Button>
        ) : (
          <Button variant="ghost" size="sm" aria-label={`Add a plan to ${formatLongDate(date)}`}>
            <Plus aria-hidden /> Add
          </Button>
        )
      }
      title={activity ? 'Edit plan' : 'Add a plan'}
      srDescription={activity ? `Change ${activity.title}.` : `Add something to do on ${formatLongDate(date)}.`}
      wide
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <TextField label="What" value={form.title} onChange={(e) => set({ title: e.target.value })} maxLength={120} required placeholder="Sunrise at Nahargarh Fort" error={errors.title} />
        <div className="grid gap-4 sm:grid-cols-2">
          <SelectField label="Day" value={form.date} onChange={(e) => set({ date: e.target.value })} error={errors.date}>
            {trip.days.map((d) => (
              <option key={d.id} value={d.date}>
                Day {d.number}, {formatDayHeading(d.date)}
              </option>
            ))}
          </SelectField>
          <SelectField label="Kind" value={form.kind} onChange={(e) => set({ kind: e.target.value as ActivityKind })} error={errors.kind}>
            {Object.entries(activityKinds).map(([k, label]) => (
              <option key={k} value={k}>
                {label}
              </option>
            ))}
          </SelectField>
        </div>
        <div className="grid grid-cols-2 gap-4">
          <TextField label="From" type="time" value={form.startTime} onChange={(e) => set({ startTime: e.target.value })} hint="Optional" error={errors.startTime} />
          <TextField label="Until" type="time" value={form.endTime} onChange={(e) => set({ endTime: e.target.value })} hint="Optional" error={errors.endTime} />
        </div>
        <TextField label="Where" value={form.place} onChange={(e) => set({ place: e.target.value })} maxLength={200} hint="Optional" error={errors.place} />
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField
            label={`Estimated cost (${trip.currency})`}
            type="number"
            inputMode="decimal"
            min={0}
            step="0.01"
            value={form.estimatedCost}
            onChange={(e) => set({ estimatedCost: e.target.value })}
            hint="Optional"
            error={errors.estimatedCost}
          />
          <TextField label="Booking reference" value={form.bookingReference} onChange={(e) => set({ bookingReference: e.target.value })} maxLength={100} hint="Optional. Never card details." error={errors.bookingReference} />
        </div>
        <TextArea label="Notes" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={2000} rows={2} hint="Optional" error={errors.notes} />
        <ModalError error={save.error} show={Object.keys(errors).length === 0} />
        <ModalActions busy={save.isPending} submitLabel={activity ? 'Save changes' : 'Add plan'} disabled={!form.title.trim()} />
      </form>
    </Modal>
  )
}

function DayDialog({ trip, day }: { trip: TripDetail; day: TripDay }) {
  const [open, setOpen] = useState(false)
  const [title, setTitle] = useState(day.title ?? '')
  const [notes, setNotes] = useState(day.notes ?? '')
  const [version, setVersion] = useState(day.version)
  const save = useTripMutation(() => tripApi(trip.id).send('PUT', `/days/${day.date}`, { title: title || null, notes: notes || null, version }))
  const errors = save.isError ? fieldErrors(save.error) : {}

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setTitle(day.title ?? '')
          setNotes(day.notes ?? '')
          setVersion(day.version)
          save.reset()
        }
      }}
      trigger={
        <Button variant="ghost" size="sm" aria-label={`Name or add notes to day ${day.number}`}>
          <Pencil aria-hidden /> Day notes
        </Button>
      }
      title={`Day ${day.number}, ${formatDayHeading(day.date)}`}
      srDescription="Give the day a name and notes."
    >
      <form
        className="mt-4 space-y-4"
        onSubmit={(e) => {
          e.preventDefault()
          save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <TextField label="Name for the day" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={120} placeholder="Old city on foot" hint="Optional" error={errors.title} />
        <TextArea label="Notes" value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={2000} rows={4} hint="Optional" error={errors.notes} />
        <ModalError error={save.error} show={Object.keys(errors).length === 0} />
        <ModalActions busy={save.isPending} submitLabel="Save" />
      </form>
    </Modal>
  )
}

function RouteSection({ trip, canEdit }: { trip: TripDetail; canEdit: boolean }) {
  const add = useTripMutation((body: { slug?: string; name?: string }) => tripApi(trip.id).send('POST', '/stops', body))
  const remove = useTripMutation((id: string) => tripApi(trip.id).send('DELETE', `/stops/${id}`))
  const reorder = useTripMutation((ids: string[]) => tripApi(trip.id).send('PUT', '/stops/order', { ids }))
  const [custom, setCustom] = useState('')
  const busy = add.isPending || remove.isPending || reorder.isPending

  return (
    <section aria-labelledby="route-heading" className="rounded-lg border border-line bg-raised p-5 xl:sticky xl:top-24">
      <h2 id="route-heading" className="font-medium text-ink">
        Route
      </h2>
      {trip.stops.length === 0 ? (
        <p className="mt-2 text-sm text-ink-muted">No places yet.</p>
      ) : (
        <ol aria-label="Places on the route" className="mt-3 space-y-1">
          {trip.stops.map((s, i) => (
            <li key={s.id} className="flex items-center justify-between gap-2 text-sm">
              <span className="min-w-0">
                <span className="text-ink-faint tabular-nums">{i + 1}.</span>{' '}
                {s.slug ? (
                  <Link to={`/destinations/${s.slug}`} className="font-medium text-ink underline-offset-4 hover:underline">
                    {s.name}
                  </Link>
                ) : (
                  <span className="font-medium text-ink">{s.name}</span>
                )}
                {s.country && <span className="text-ink-muted">, {s.country}</span>}
              </span>
              {canEdit && (
                <span className="flex shrink-0">
                  <Button variant="ghost" size="icon" className="size-7" aria-label={`Move ${s.name} earlier`} disabled={i === 0 || busy} onClick={() => reorder.mutate(moved(trip.stops, s.id, -1))}>
                    <ArrowUp aria-hidden />
                  </Button>
                  <Button
                    variant="ghost"
                    size="icon"
                    className="size-7"
                    aria-label={`Move ${s.name} later`}
                    disabled={i === trip.stops.length - 1 || busy}
                    onClick={() => reorder.mutate(moved(trip.stops, s.id, 1))}
                  >
                    <ArrowDown aria-hidden />
                  </Button>
                  <Button variant="ghost" size="icon" className="size-7" aria-label={`Remove ${s.name}`} disabled={busy} onClick={() => remove.mutate(s.id)}>
                    <Trash2 aria-hidden />
                  </Button>
                </span>
              )}
            </li>
          ))}
        </ol>
      )}
      {canEdit && trip.stops.length < 30 && (
        <div className="mt-5 space-y-4 border-t border-line pt-4">
          <PlacePicker label="Add a place" exclude={trip.stops.flatMap((s) => (s.slug ? [s.slug] : []))} disabled={busy} onPick={(p) => add.mutate({ slug: p.slug })} />
          <form
            className="flex items-end gap-2"
            onSubmit={(e) => {
              e.preventDefault()
              const name = custom.trim()
              if (!name) return
              setCustom('')
              add.mutate({ name }, { onError: () => setCustom((current) => current || name) })
            }}
          >
            <TextField label="Or type a place" className="min-w-0 flex-1" value={custom} onChange={(e) => setCustom(e.target.value)} maxLength={100} placeholder="Grandma’s house" />
            <Button type="submit" variant="secondary" disabled={busy || !custom.trim()}>
              Add
            </Button>
          </form>
        </div>
      )}
      {(add.isError || remove.isError || reorder.isError) && (
        <div className="mt-4">
          <FormMessage tone="error">{(add.error ?? remove.error ?? reorder.error)?.message}</FormMessage>
        </div>
      )}
    </section>
  )
}
