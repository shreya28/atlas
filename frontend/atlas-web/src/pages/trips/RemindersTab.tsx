import { BellRing, LoaderCircle, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { fieldErrors } from '@/lib/api'
import { addDays, tripApi, useReminders, useTripMutation, type TripDetail } from '@/lib/trips'

const when = new Intl.DateTimeFormat('en-IN', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit' })

export default function RemindersTab({ trip }: { trip: TripDetail }) {
  const reminders = useReminders(trip.id)
  const remove = useTripMutation((id: string) => tripApi(trip.id).send('DELETE', `/reminders/${id}`))

  return (
    <div className="max-w-3xl">
      <h2 className="font-display text-display-sm text-ink">Reminders</h2>
      <p className="mt-2 text-ink-muted">We email you at the time you choose, at your confirmed address. Reminders are yours alone.</p>
      <AddReminder trip={trip} />
      <div className="mt-8">
        {reminders.isPending ? (
          <Skeleton className="h-24 w-full" />
        ) : reminders.isError ? (
          <LoadError title="Your reminders couldn’t be loaded" error={reminders.error} onRetry={() => reminders.refetch()} />
        ) : reminders.data.length === 0 ? (
          <EmptyState icon={<BellRing className="size-6 text-forest" aria-hidden />} title="No reminders set">
            For example: check in online the day before the flight, or confirm the taxi.
          </EmptyState>
        ) : (
          <ul aria-label="Reminders" className="divide-y divide-line rounded-lg border border-line bg-raised">
            {reminders.data.map((r) => (
              <li key={r.id} className="flex items-start justify-between gap-3 px-5 py-3">
                <div className="min-w-0">
                  <p className="text-ink [overflow-wrap:anywhere]">{r.text}</p>
                  <p className="mt-0.5 text-sm text-ink-muted">
                    {when.format(new Date(r.remindAt))} · {r.sentAt ? 'Sent' : 'Scheduled'}
                  </p>
                </div>
                <Button variant="ghost" size="icon" aria-label={`Delete reminder: ${r.text}`} disabled={remove.isPending} onClick={() => remove.mutate(r.id)}>
                  {remove.isPending && remove.variables === r.id ? <LoaderCircle className="animate-spin" aria-hidden /> : <Trash2 aria-hidden />}
                </Button>
              </li>
            ))}
          </ul>
        )}
        {remove.isError && <FormMessage tone="error">{remove.error.message}</FormMessage>}
      </div>
    </div>
  )
}

function AddReminder({ trip }: { trip: TripDetail }) {
  const [at, setAt] = useState(() => `${addDays(trip.startDate, -1)}T18:00`)
  const [text, setText] = useState('')
  const add = useTripMutation((body: { remindAt: string; text: string }) => tripApi(trip.id).send('POST', '/reminders', body))
  const errors = add.isError ? fieldErrors(add.error) : {}

  return (
    <form
      className="mt-6 grid gap-3 rounded-lg border border-line bg-raised p-5 sm:grid-cols-[14rem_minmax(0,1fr)_auto] sm:items-start"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        const value = text.trim()
        if (!value || !at) return
        // Cleared at once so typing the next reminder is never wiped by this one finishing; put back if it fails.
        setText('')
        add.mutate({ remindAt: new Date(at).toISOString(), text: value }, { onError: () => setText((current) => current || value) })
      }}
    >
      <TextField label="When (your time)" type="datetime-local" value={at} onChange={(e) => setAt(e.target.value)} required error={errors.remindAt} />
      <TextField label="Remind me to" value={text} onChange={(e) => setText(e.target.value)} maxLength={300} placeholder="Check in online" error={errors.text} />
      <Button type="submit" className="sm:mt-7" disabled={!text.trim() || !at}>
        {add.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
        Set reminder
      </Button>
      {add.isError && Object.keys(errors).length === 0 && (
        <div className="sm:col-span-3">
          <FormMessage tone="error">{add.error.message}</FormMessage>
        </div>
      )}
    </form>
  )
}
