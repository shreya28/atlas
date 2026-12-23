import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CalendarDays, LoaderCircle, Sparkles, X } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { FormMessage, SelectField, TextArea, TextField } from '@/components/forms/fields'
import { AiNotice } from '@/components/planner/AiNotice'
import { PlacePicker } from '@/components/trips/PlacePicker'
import { Button } from '@/components/ui/button'
import { apiGet, apiSend, fieldErrors } from '@/lib/api'
import type { DestinationDetail } from '@/lib/destinations'
import { maxTravellers, paces, planEnd, planLength, plannerKey, usePlannerStatus, usePlans, type Pace, type Plan } from '@/lib/planner'
import { currencies, travelStyles, useSession } from '@/lib/session'
import { addDays, daysBetween, formatDateRange, localToday } from '@/lib/trips'
import { cn } from '@/lib/utils'

type Picked = { slug: string; name: string; country: string }

export function PlannerPage() {
  const [params] = useSearchParams()
  const preset = params.get('place')
  const place = useQuery({
    queryKey: ['catalogue', 'detail', preset],
    queryFn: () => apiGet<DestinationDetail>(`/api/v1/destinations/${encodeURIComponent(preset ?? '')}`),
    enabled: !!preset,
  })

  return (
    <div className="mx-auto grid max-w-5xl gap-12 px-5 py-8 sm:px-8 lg:py-12 xl:grid-cols-[minmax(0,1fr)_18rem]">
      <div>
        <h1 className="font-display text-display-md text-ink">AI trip planner</h1>
        <p className="mt-2 max-w-xl text-lg text-ink-muted">Say where and when. You get a day-by-day plan to change as you like, then keep in My trips.</p>
        {preset && place.isPending ? (
          <p className="mt-8 flex items-center gap-2 text-ink-muted" role="status">
            <LoaderCircle className="size-4 animate-spin" aria-hidden /> Loading the place…
          </p>
        ) : (
          <PlanForm initial={place.data ? { slug: place.data.place.slug, name: place.data.place.name, country: place.data.place.countryName } : null} />
        )}
      </div>
      <aside>
        <YourPlans />
      </aside>
    </div>
  )
}

function PlanForm({ initial }: { initial: Picked | null }) {
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const status = usePlannerStatus()
  const preferences = useSession().data?.user?.preferences
  const [today] = useState(() => localToday())
  const [place, setPlace] = useState(initial)
  const [start, setStart] = useState(() => addDays(today, 30))
  const [end, setEnd] = useState(() => addDays(today, 32))
  const [travellers, setTravellers] = useState('2')
  const [budget, setBudget] = useState('')
  const [currency, setCurrency] = useState<string | null>(null)
  const [pace, setPace] = useState<Pace>('balanced')
  const [interests, setInterests] = useState<string[] | null>(null)
  const [notes, setNotes] = useState('')
  const [useAi, setUseAi] = useState(true)
  const [accepted, setAccepted] = useState(false)
  const [tried, setTried] = useState(false)

  const chosenCurrency = currency ?? preferences?.currency ?? 'INR'
  const chosenInterests = interests ?? preferences?.travelStyles ?? []
  const length = planLength(start, end)
  const outOfRequests = status.data?.aiRequestsLeft === 0
  const withAi = useAi && !outOfRequests
  const needsConsent = withAi && status.data?.hasConsent === false

  const create = useMutation({
    mutationFn: async () => {
      if (needsConsent) await apiSend('PUT', '/api/v1/planner/consent', { isAdult: true, noticeVersion: status.data!.noticeVersion })
      return apiSend<Plan>('POST', '/api/v1/planner/plans', {
        place: place!.slug,
        startDate: start,
        days: length.days,
        travellers: Number(travellers),
        budget: budget === '' ? null : Number(budget),
        currency: chosenCurrency,
        pace,
        interests: chosenInterests,
        notes: notes || null,
        useAi: withAi,
      })
    },
    onSuccess: async (plan) => {
      navigate(`/planner/${plan.id}`)
      await queryClient.invalidateQueries({ queryKey: plannerKey })
    },
  })
  const errors = create.isError ? fieldErrors(create.error) : {}

  return (
    <form
      className="mt-8 space-y-6"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        setTried(true)
        if (place && !length.error && (!needsConsent || accepted) && (!useAi || status.data)) create.mutate()
      }}
    >
      <div>
        {place ? (
          <>
            <p className="text-sm font-medium text-ink">Where to</p>
            <p className="mt-1.5 inline-flex items-center gap-1 rounded-full border border-line-strong bg-raised py-1 pr-1 pl-3 text-ink">
              {place.name}, {place.country}
              <button type="button" onClick={() => setPlace(null)} className="ml-1 rounded-full p-1 text-ink-muted hover:bg-surface hover:text-ink" aria-label={`Change from ${place.name}`}>
                <X className="size-4" aria-hidden />
              </button>
            </p>
          </>
        ) : (
          <PlacePicker label="Where to" exclude={[]} onPick={(p) => setPlace({ slug: p.slug, name: p.name, country: p.countryName })} />
        )}
        {((tried && !place) || errors.place) && (
          <p role="alert" className="mt-1.5 text-sm text-danger">
            {errors.place ?? 'Choose where you’re going.'}
          </p>
        )}
      </div>

      <div className="grid gap-4 sm:grid-cols-2">
        <TextField
          label="First day"
          type="date"
          value={start}
          min={today}
          onChange={(e) => {
            const value = e.target.value
            if (value && start && end) setEnd(addDays(value, daysBetween(start, end)))
            setStart(value)
          }}
          required
          error={errors.startDate}
        />
        <TextField
          label="Last day"
          type="date"
          value={end}
          min={start || today}
          onChange={(e) => setEnd(e.target.value)}
          required
          error={length.error ?? errors.days}
          hint={`${length.days} ${length.days === 1 ? 'day' : 'days'}`}
        />
      </div>

      <div className="grid gap-4 sm:grid-cols-3">
        <TextField label="Travellers" type="number" inputMode="numeric" min={1} max={maxTravellers} value={travellers} onChange={(e) => setTravellers(e.target.value)} error={errors.travellers} />
        <TextField label="Budget" type="number" inputMode="decimal" min={1} value={budget} onChange={(e) => setBudget(e.target.value)} placeholder="Optional" error={errors.budget} />
        <SelectField label="Currency" value={chosenCurrency} onChange={(e) => setCurrency(e.target.value)} error={errors.currency}>
          {[...new Set([chosenCurrency, ...currencies])].map((c) => (
            <option key={c}>{c}</option>
          ))}
        </SelectField>
      </div>
      <p className="-mt-3 text-sm text-ink-muted">The budget covers food, activities and getting around, for the whole group. Not flights or stays.</p>

      <Choices legend="Pace" type="radio" options={Object.entries(paces).map(([value, label]) => ({ value, label }))} chosen={[pace]} onToggle={(v) => setPace(v as Pace)} />
      <Choices
        legend="Interests"
        type="checkbox"
        options={travelStyles}
        chosen={chosenInterests}
        onToggle={(v) => setInterests(chosenInterests.includes(v) ? chosenInterests.filter((x) => x !== v) : [...chosenInterests, v])}
      />
      <TextArea
        label="Anything else?"
        hint="Optional. Such as food you avoid, or how much you like to walk. Leave out names and private details."
        value={notes}
        onChange={(e) => setNotes(e.target.value)}
        maxLength={1000}
        rows={3}
        error={errors.notes}
      />

      <Choices
        legend="How to make the plan"
        type="radio"
        options={[
          { value: 'ai', label: 'With AI' },
          { value: 'catalogue', label: 'Without AI' },
        ]}
        chosen={[withAi ? 'ai' : 'catalogue']}
        disabled={outOfRequests ? ['ai'] : []}
        onToggle={(v) => setUseAi(v === 'ai')}
      />
      <p className="-mt-3 text-sm text-ink-muted">
        {withAi
          ? `AI uses everything above.${status.data ? ` You have ${status.data.aiRequestsLeft} of ${status.data.aiRequestsPerDay} AI requests left today.` : ''}`
          : `${outOfRequests ? 'You’ve used today’s AI requests. ' : ''}Without AI, the plan is built from sights in the Atlas catalogue. It has no meals or costs and doesn’t use your notes or budget.`}
      </p>
      {needsConsent && <AiNotice accepted={accepted} onChange={setAccepted} error={tried && !accepted ? 'Tick this to plan with AI, or choose “Without AI”.' : undefined} />}

      {create.isError && Object.keys(errors).length === 0 && <FormMessage tone="error">{create.error.message}</FormMessage>}
      {useAi && status.isError && <FormMessage tone="error">{status.error.message}</FormMessage>}
      <div className="flex flex-wrap items-center gap-4">
        <Button type="submit" size="lg" disabled={create.isPending}>
          {create.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Sparkles aria-hidden />}
          Make my plan
        </Button>
        <p role="status" className="text-sm text-ink-muted">
          {create.isPending ? (withAi ? 'Making your plan. This can take up to a minute.' : 'Making your plan…') : ''}
        </p>
      </div>
    </form>
  )
}

function Choices(props: { legend: string; type: 'radio' | 'checkbox'; options: readonly { value: string; label: string }[]; chosen: readonly string[]; disabled?: readonly string[]; onToggle: (value: string) => void }) {
  return (
    <fieldset>
      <legend className="text-sm font-medium text-ink">{props.legend}</legend>
      <div className="mt-2 flex flex-wrap gap-2">
        {props.options.map((o) => {
          const on = props.chosen.includes(o.value)
          const off = props.disabled?.includes(o.value)
          return (
            <label
              key={o.value}
              className={cn(
                'cursor-pointer rounded-full border px-3.5 py-1.5 text-sm transition-colors has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus',
                on ? 'border-forest bg-sage-wash text-forest' : 'border-line-strong text-ink-muted hover:text-ink',
                off && 'cursor-not-allowed opacity-60',
              )}
            >
              <input type={props.type} name={props.legend} value={o.value} checked={on} disabled={off} onChange={() => props.onToggle(o.value)} className="sr-only" />
              {o.label}
            </label>
          )
        })}
      </div>
    </fieldset>
  )
}

function YourPlans() {
  const plans = usePlans()
  return (
    <section aria-labelledby="your-plans">
      <h2 id="your-plans" className="font-display text-display-sm text-ink">
        Your plans
      </h2>
      {plans.isPending ? (
        <p className="mt-3 text-sm text-ink-muted">Loading…</p>
      ) : plans.isError ? (
        <p className="mt-3 text-sm text-danger">{plans.error.message}</p>
      ) : plans.data.length === 0 ? (
        <p className="mt-3 text-sm text-ink-muted">Plans you make are kept here. Only you can see them.</p>
      ) : (
        <ul aria-labelledby="your-plans" className="mt-3 divide-y divide-line border-y border-line">
          {plans.data.map((p) => (
            <li key={p.id} className="relative py-3">
              <Link to={`/planner/${p.id}`} className="font-medium text-ink after:absolute after:inset-0 hover:text-forest">
                {p.place}
              </Link>
              <p className="mt-0.5 flex items-center gap-1.5 text-sm text-ink-muted">
                <CalendarDays className="size-3.5" aria-hidden /> {formatDateRange(p.startDate, planEnd(p.startDate, p.days))}
              </p>
              {p.saved && <p className="mt-0.5 text-sm text-forest">Saved to My trips</p>}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
