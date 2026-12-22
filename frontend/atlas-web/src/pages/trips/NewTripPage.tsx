import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, LoaderCircle, X } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { PlacePicker } from '@/components/trips/PlacePicker'
import { Button } from '@/components/ui/button'
import { apiGet, apiSend, fieldErrors } from '@/lib/api'
import type { DestinationDetail } from '@/lib/destinations'
import { useSession } from '@/lib/session'
import { addDays, daysBetween, deviceTimeZone, localToday, maxTripDays, timeZoneOptions, tripsKey } from '@/lib/trips'

type PickedPlace = { slug: string; name: string; country: string }

export function NewTripPage() {
  const [params] = useSearchParams()
  const preset = params.get('place')
  const presetPlace = useQuery({
    queryKey: ['catalogue', 'detail', preset],
    queryFn: () => apiGet<DestinationDetail>(`/api/v1/destinations/${encodeURIComponent(preset ?? '')}`),
    enabled: !!preset,
  })

  return (
    <div className="mx-auto max-w-2xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/trips" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> My trips
      </Link>
      <h1 className="font-display text-display-md text-ink">Plan a new trip</h1>
      <p className="mt-2 text-lg text-ink-muted">A name and dates are enough to start. You can change everything later.</p>
      {preset && presetPlace.isPending ? (
        <p className="mt-8 flex items-center gap-2 text-ink-muted" role="status">
          <LoaderCircle className="size-4 animate-spin" aria-hidden /> Loading the place…
        </p>
      ) : (
        <NewTripForm initial={presetPlace.data ? [{ slug: presetPlace.data.place.slug, name: presetPlace.data.place.name, country: presetPlace.data.place.countryName }] : []} />
      )}
    </div>
  )
}

function NewTripForm({ initial }: { initial: PickedPlace[] }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const session = useSession()
  const [today] = useState(() => localToday())
  const [title, setTitle] = useState(initial.length ? `Trip to ${initial[0].name}` : '')
  const [startDate, setStartDate] = useState(() => addDays(today, 30))
  const [endDate, setEndDate] = useState(() => addDays(today, 34))
  const [timeZone, setTimeZone] = useState(() => deviceTimeZone())
  const [currency, setCurrency] = useState<string | null>(null)
  const [notes, setNotes] = useState('')
  const [places, setPlaces] = useState<PickedPlace[]>(initial)
  const [zones] = useState(() => timeZoneOptions(deviceTimeZone()))
  const effectiveCurrency = currency ?? session.data?.user?.preferences.currency ?? 'INR'

  const create = useMutation({
    mutationFn: () =>
      apiSend<{ id: string }>('POST', '/api/v1/trips', {
        title,
        startDate,
        endDate,
        timeZone,
        currency: effectiveCurrency,
        notes: notes || null,
        places: places.map((p) => p.slug),
      }),
    onSuccess: async ({ id }) => {
      await queryClient.invalidateQueries({ queryKey: tripsKey })
      navigate(`/trips/${id}`, { replace: true })
    },
  })
  const errors = create.isError ? fieldErrors(create.error) : {}
  const length = daysBetween(startDate, endDate) + 1
  const lengthError = !startDate || !endDate ? undefined : length < 1 ? 'The trip ends before it starts.' : length > maxTripDays ? `A trip can be up to ${maxTripDays} days long.` : undefined

  return (
    <form
      className="mt-8 space-y-6"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        if (!lengthError && title.trim()) create.mutate()
      }}
    >
      <TextField label="Trip name" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={120} required autoFocus placeholder="Monsoon in Kerala" error={errors.title} />
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField
          label="First day"
          type="date"
          value={startDate}
          min="2000-01-01"
          max="2100-12-31"
          onChange={(e) => {
            const value = e.target.value
            // Keep the length when the start moves, as people usually shift a trip rather than resize it.
            if (value && startDate && endDate) setEndDate(addDays(value, daysBetween(startDate, endDate)))
            setStartDate(value)
          }}
          required
          error={errors.startDate}
        />
        <TextField
          label="Last day"
          type="date"
          value={endDate}
          min={startDate || '2000-01-01'}
          max="2100-12-31"
          onChange={(e) => setEndDate(e.target.value)}
          required
          error={errors.endDate ?? lengthError}
          hint={length >= 1 && length <= maxTripDays ? `${length} ${length === 1 ? 'day' : 'days'}` : undefined}
        />
      </div>

      <fieldset>
        <legend className="text-sm font-medium text-ink">Places</legend>
        <p className="mt-1 text-sm text-ink-muted">Optional. Add them in the order you’ll visit.</p>
        {places.length > 0 && (
          <ol aria-label="Places on this trip" className="mt-3 flex flex-wrap gap-2">
            {places.map((p, i) => (
              <li key={p.slug} className="inline-flex items-center gap-1 rounded-full border border-line-strong bg-raised py-1 pr-1 pl-3 text-sm">
                <span className="text-ink-faint">{i + 1}.</span> {p.name}
                <button
                  type="button"
                  onClick={() => setPlaces(places.filter((x) => x.slug !== p.slug))}
                  className="ml-1 rounded-full p-1 text-ink-muted hover:bg-surface hover:text-ink"
                  aria-label={`Remove ${p.name}`}
                >
                  <X className="size-3.5" aria-hidden />
                </button>
              </li>
            ))}
          </ol>
        )}
        <div className="mt-3">
          <PlacePicker
            label="Add a place"
            exclude={places.map((p) => p.slug)}
            disabled={places.length >= 30}
            onPick={(p) => {
              setPlaces([...places, { slug: p.slug, name: p.name, country: p.countryName }])
              if (!title.trim()) setTitle(`Trip to ${p.name}`)
            }}
          />
        </div>
      </fieldset>

      <div className="grid gap-4 sm:grid-cols-2">
        <SelectField label="Time zone" value={timeZone} onChange={(e) => setTimeZone(e.target.value)} hint="Where the trip happens; decides when it’s “today”." error={errors.timeZone}>
          {zones.map((z) => (
            <option key={z} value={z}>
              {z.replaceAll('_', ' ')}
            </option>
          ))}
        </SelectField>
        <TextField
          label="Currency for estimates"
          value={effectiveCurrency}
          onChange={(e) => setCurrency(e.target.value.toUpperCase().slice(0, 3))}
          maxLength={3}
          pattern="[A-Z]{3}"
          hint="Three letters, such as INR or EUR."
          error={errors.currency}
        />
      </div>
      <TextArea label="Notes" hint="Optional. Anything worth remembering about the trip." value={notes} onChange={(e) => setNotes(e.target.value)} maxLength={4000} rows={3} error={errors.notes} />

      {create.isError && Object.keys(errors).length === 0 && <FormMessage tone="error">{create.error.message}</FormMessage>}
      <div className="flex gap-3">
        <Button type="submit" size="lg" disabled={create.isPending || !title.trim() || !!lengthError}>
          {create.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
          Create trip
        </Button>
        <Button asChild variant="secondary" size="lg">
          <Link to="/trips">Cancel</Link>
        </Button>
      </div>
    </form>
  )
}
