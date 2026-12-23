import { BedDouble, Pencil, Plus, TrainFront, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { EmptyState } from '@/components/destinations/States'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { fieldErrors } from '@/lib/api'
import { formatDate, formatLocalDateTime, transportModes, tripApi, useTripMutation, type Stay, type TransportLeg, type TransportMode, type TripDetail } from '@/lib/trips'

export default function BookingsTab({ trip, canEdit }: { trip: TripDetail; canEdit: boolean }) {
  const removeStay = useTripMutation((id: string) => tripApi(trip.id).send('DELETE', `/stays/${id}`))
  const removeLeg = useTripMutation((id: string) => tripApi(trip.id).send('DELETE', `/transport/${id}`))
  const outside = (from: string, to: string) => to < trip.startDate || from > trip.endDate

  return (
    <div className="space-y-12">
      <p className="max-w-2xl text-ink-muted">Keep booking references here, never card or payment details. Attach the confirmations themselves on the Documents tab.</p>
      <section aria-labelledby="stays-heading">
        <div className="flex items-center justify-between gap-3">
          <h2 id="stays-heading" className="font-display text-display-sm text-ink">
            Where you’re staying
          </h2>
          {canEdit && <StayDialog trip={trip} />}
        </div>
        {trip.stays.length === 0 ? (
          <EmptyState className="mt-4" icon={<BedDouble className="size-6 text-forest" aria-hidden />} title="No stays yet">
            Add hotels, homestays or friends’ places with their dates.
          </EmptyState>
        ) : (
          <ul aria-label="Stays" className="mt-4 divide-y divide-line rounded-lg border border-line bg-raised">
            {trip.stays.map((s) => (
              <li key={s.id} className="flex flex-col gap-2 px-5 py-4 sm:flex-row sm:items-start sm:justify-between">
                <div className="min-w-0">
                  <p className="font-medium text-ink [overflow-wrap:anywhere]">{s.name}</p>
                  <p className="mt-0.5 text-sm text-ink-muted">
                    {formatDate(s.checkIn)} to {formatDate(s.checkOut)} · {s.nights} {s.nights === 1 ? 'night' : 'nights'}
                    {s.bookingReference && <> · Ref. {s.bookingReference}</>}
                  </p>
                  {s.address && <p className="mt-0.5 text-sm text-ink-muted">{s.address}</p>}
                  {s.notes && <p className="mt-1 text-sm whitespace-pre-line text-ink-muted">{s.notes}</p>}
                  {outside(s.checkIn, s.checkOut) && <p className="mt-1 text-sm text-danger">Outside the trip’s dates.</p>}
                </div>
                {canEdit && (
                  <div className="flex shrink-0 gap-0.5 self-end sm:self-start">
                    <StayDialog trip={trip} stay={s} />
                    <Button variant="ghost" size="icon" aria-label={`Delete ${s.name}`} disabled={removeStay.isPending} onClick={() => removeStay.mutate(s.id)}>
                      <Trash2 aria-hidden />
                    </Button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
        {removeStay.isError && <FormMessage tone="error">{removeStay.error.message}</FormMessage>}
      </section>

      <section aria-labelledby="transport-heading">
        <div className="flex items-center justify-between gap-3">
          <h2 id="transport-heading" className="font-display text-display-sm text-ink">
            Getting there and around
          </h2>
          {canEdit && <TransportDialog trip={trip} />}
        </div>
        {trip.transport.length === 0 ? (
          <EmptyState className="mt-4" icon={<TrainFront className="size-6 text-forest" aria-hidden />} title="No journeys yet">
            Add flights, trains, buses or drives with their local times.
          </EmptyState>
        ) : (
          <ul aria-label="Journeys" className="mt-4 divide-y divide-line rounded-lg border border-line bg-raised">
            {trip.transport.map((l) => (
              <li key={l.id} className="flex flex-col gap-2 px-5 py-4 sm:flex-row sm:items-start sm:justify-between">
                <div className="min-w-0">
                  <p className="font-medium text-ink [overflow-wrap:anywhere]">
                    {l.fromPlace} → {l.toPlace}
                  </p>
                  <p className="mt-0.5 text-sm text-ink-muted">
                    {transportModes[l.mode]}
                    {l.carrier && <> · {l.carrier}</>} · Leaves {formatLocalDateTime(l.departLocal)}
                    {l.arriveLocal && <>, arrives {formatLocalDateTime(l.arriveLocal)}</>}
                    {l.bookingReference && <> · Ref. {l.bookingReference}</>}
                  </p>
                  {l.notes && <p className="mt-1 text-sm whitespace-pre-line text-ink-muted">{l.notes}</p>}
                  {outside(l.departLocal.slice(0, 10), (l.arriveLocal ?? l.departLocal).slice(0, 10)) && <p className="mt-1 text-sm text-ink-muted">Outside the trip’s dates.</p>}
                </div>
                {canEdit && (
                  <div className="flex shrink-0 gap-0.5 self-end sm:self-start">
                    <TransportDialog trip={trip} leg={l} />
                    <Button variant="ghost" size="icon" aria-label={`Delete ${l.fromPlace} to ${l.toPlace}`} disabled={removeLeg.isPending} onClick={() => removeLeg.mutate(l.id)}>
                      <Trash2 aria-hidden />
                    </Button>
                  </div>
                )}
              </li>
            ))}
          </ul>
        )}
        {removeLeg.isError && <FormMessage tone="error">{removeLeg.error.message}</FormMessage>}
        <p className="mt-3 text-sm text-ink-faint">Times are local at each end, so an arrival can read earlier than its departure across time zones.</p>
      </section>
    </div>
  )
}

type StayForm = { name: string; address: string; checkIn: string; checkOut: string; bookingReference: string; notes: string; version: number | null }

function StayDialog({ trip, stay }: { trip: TripDetail; stay?: Stay }) {
  const initial = (): StayForm =>
    stay
      ? { name: stay.name, address: stay.address ?? '', checkIn: stay.checkIn, checkOut: stay.checkOut, bookingReference: stay.bookingReference ?? '', notes: stay.notes ?? '', version: stay.version }
      : { name: '', address: '', checkIn: trip.startDate, checkOut: trip.endDate > trip.startDate ? trip.endDate : trip.startDate, bookingReference: '', notes: '', version: null }
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState<StayForm>(initial)
  const set = (patch: Partial<StayForm>) => setForm((f) => ({ ...f, ...patch }))
  const save = useTripMutation(() => {
    const body = { ...form, address: form.address || null, bookingReference: form.bookingReference || null, notes: form.notes || null }
    return stay ? tripApi(trip.id).send('PUT', `/stays/${stay.id}`, body) : tripApi(trip.id).send('POST', '/stays', body)
  })
  const errors = save.isError ? fieldErrors(save.error) : {}

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(initial())
          save.reset()
        }
      }}
      trigger={
        stay ? (
          <Button variant="ghost" size="icon" aria-label={`Edit ${stay.name}`}>
            <Pencil aria-hidden />
          </Button>
        ) : (
          <Button variant="secondary">
            <Plus aria-hidden /> Add a stay
          </Button>
        )
      }
      title={stay ? 'Edit stay' : 'Add a stay'}
      srDescription="Where you’re sleeping and for which nights."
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
        <TextField label="Name" value={form.name} onChange={(e) => set({ name: e.target.value })} maxLength={120} required placeholder="Lake view haveli" error={errors.name} />
        <div className="grid grid-cols-2 gap-4">
          <TextField label="Check-in" type="date" value={form.checkIn} onChange={(e) => set({ checkIn: e.target.value })} required error={errors.checkIn} />
          <TextField label="Check-out" type="date" value={form.checkOut} min={form.checkIn} onChange={(e) => set({ checkOut: e.target.value })} required error={errors.checkOut} />
        </div>
        <TextField label="Address" value={form.address} onChange={(e) => set({ address: e.target.value })} maxLength={300} hint="Optional" error={errors.address} />
        <TextField label="Booking reference" value={form.bookingReference} onChange={(e) => set({ bookingReference: e.target.value })} maxLength={100} hint="Optional. Never card details." error={errors.bookingReference} />
        <TextArea label="Notes" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={2000} rows={2} hint="Optional" error={errors.notes} />
        <ModalError error={save.error} show={Object.keys(errors).length === 0} />
        <ModalActions busy={save.isPending} submitLabel={stay ? 'Save changes' : 'Add stay'} disabled={!form.name.trim()} />
      </form>
    </Modal>
  )
}

type LegForm = { mode: TransportMode; fromPlace: string; toPlace: string; departDate: string; departTime: string; arriveDate: string; arriveTime: string; carrier: string; bookingReference: string; notes: string; version: number | null }

function TransportDialog({ trip, leg }: { trip: TripDetail; leg?: TransportLeg }) {
  const initial = (): LegForm =>
    leg
      ? {
          mode: leg.mode,
          fromPlace: leg.fromPlace,
          toPlace: leg.toPlace,
          departDate: leg.departLocal.slice(0, 10),
          departTime: leg.departLocal.slice(11, 16),
          arriveDate: leg.arriveLocal?.slice(0, 10) ?? '',
          arriveTime: leg.arriveLocal?.slice(11, 16) ?? '',
          carrier: leg.carrier ?? '',
          bookingReference: leg.bookingReference ?? '',
          notes: leg.notes ?? '',
          version: leg.version,
        }
      : { mode: 'train', fromPlace: '', toPlace: '', departDate: trip.startDate, departTime: '09:00', arriveDate: '', arriveTime: '', carrier: '', bookingReference: '', notes: '', version: null }
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState<LegForm>(initial)
  const set = (patch: Partial<LegForm>) => setForm((f) => ({ ...f, ...patch }))
  const save = useTripMutation(() => {
    const body = {
      mode: form.mode,
      fromPlace: form.fromPlace,
      toPlace: form.toPlace,
      departLocal: `${form.departDate}T${form.departTime || '00:00'}:00`,
      arriveLocal: form.arriveTime ? `${form.arriveDate || form.departDate}T${form.arriveTime}:00` : null,
      carrier: form.carrier || null,
      bookingReference: form.bookingReference || null,
      notes: form.notes || null,
      version: form.version,
    }
    return leg ? tripApi(trip.id).send('PUT', `/transport/${leg.id}`, body) : tripApi(trip.id).send('POST', '/transport', body)
  })
  const errors = save.isError ? fieldErrors(save.error) : {}

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(initial())
          save.reset()
        }
      }}
      trigger={
        leg ? (
          <Button variant="ghost" size="icon" aria-label={`Edit ${leg.fromPlace} to ${leg.toPlace}`}>
            <Pencil aria-hidden />
          </Button>
        ) : (
          <Button variant="secondary">
            <Plus aria-hidden /> Add a journey
          </Button>
        )
      }
      title={leg ? 'Edit journey' : 'Add a journey'}
      srDescription="A flight, train, bus or drive, with local times."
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
        <SelectField label="How" value={form.mode} onChange={(e) => set({ mode: e.target.value as TransportMode })} error={errors.mode}>
          {Object.entries(transportModes).map(([k, label]) => (
            <option key={k} value={k}>
              {label}
            </option>
          ))}
        </SelectField>
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="From" value={form.fromPlace} onChange={(e) => set({ fromPlace: e.target.value })} maxLength={120} required error={errors.fromPlace} />
          <TextField label="To" value={form.toPlace} onChange={(e) => set({ toPlace: e.target.value })} maxLength={120} required error={errors.toPlace} />
        </div>
        <fieldset className="grid grid-cols-2 gap-4">
          <legend className="sr-only">Departure, local time</legend>
          <TextField label="Leaves on" type="date" value={form.departDate} onChange={(e) => set({ departDate: e.target.value })} required error={errors.departLocal} />
          <TextField label="At (local time)" type="time" value={form.departTime} onChange={(e) => set({ departTime: e.target.value })} required />
        </fieldset>
        <fieldset className="grid grid-cols-2 gap-4">
          <legend className="sr-only">Arrival, local time</legend>
          <TextField label="Arrives on" type="date" value={form.arriveDate} min={form.departDate} onChange={(e) => set({ arriveDate: e.target.value })} hint="Optional" error={errors.arriveLocal} />
          <TextField label="At (local time)" type="time" value={form.arriveTime} onChange={(e) => set({ arriveTime: e.target.value })} hint="Optional" />
        </fieldset>
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="Carrier" value={form.carrier} onChange={(e) => set({ carrier: e.target.value })} maxLength={100} hint="Optional" placeholder="IndiGo, Indian Railways" error={errors.carrier} />
          <TextField label="Booking reference" value={form.bookingReference} onChange={(e) => set({ bookingReference: e.target.value })} maxLength={100} hint="Optional. PNR or ticket number." error={errors.bookingReference} />
        </div>
        <TextArea label="Notes" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={2000} rows={2} hint="Optional" error={errors.notes} />
        <ModalError error={save.error} show={Object.keys(errors).length === 0} />
        <ModalActions busy={save.isPending} submitLabel={leg ? 'Save changes' : 'Add journey'} disabled={!form.fromPlace.trim() || !form.toPlace.trim() || !form.departDate} />
      </form>
    </Modal>
  )
}
