import { ArrowRight, Luggage } from 'lucide-react'
import { useState } from 'react'
import { Link } from 'react-router'
import { Columns } from '@/components/charts/Columns'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { count, measures, monthColumns, plural, useStatistics, withoutTrips, yearColumns, type Measure, type Statistics } from '@/lib/stats'
import { formatDateRange } from '@/lib/trips'
import { cn } from '@/lib/utils'

export function StatsPage() {
  const stats = useStatistics()
  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Travel statistics</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">Counted from your finished trips and the places you marked as visited. Only you can see this.</p>
      <div className="mt-8">
        {stats.isPending ? (
          <Skeleton className="h-96 w-full" data-testid="stats-loading" />
        ) : stats.isError ? (
          <LoadError title="Your statistics couldn’t be loaded" error={stats.error} onRetry={() => stats.refetch()} />
        ) : stats.data.years.length === 0 && stats.data.totals.places === 0 ? (
          <EmptyState
            icon={<Luggage className="size-6 text-forest" aria-hidden />}
            title="Nothing to count yet"
            action={
              <div className="flex flex-wrap gap-2">
                <Button asChild>
                  <Link to="/trips/new">Add a trip</Link>
                </Button>
                <Button asChild variant="secondary">
                  <Link to="/destinations">Mark places you’ve visited</Link>
                </Button>
              </div>
            }
          >
            Trips count once they’re over. You can add old ones too, back to the year 2000.
          </EmptyState>
        ) : (
          <Overview stats={stats.data} />
        )}
      </div>
    </div>
  )
}

function Overview({ stats }: { stats: Statistics }) {
  const { totals } = stats
  const figures = [
    ['Countries', totals.countries],
    ['Places', totals.places],
    ['Trips', totals.trips],
    ['Days away', totals.days],
    ['Kilometres', totals.km],
  ] as const
  return (
    <>
      <dl className="grid grid-cols-2 gap-x-8 gap-y-6 border-b border-line pb-10 sm:grid-cols-5">
        {figures.map(([label, value], i) => (
          <div key={label} className={cn('flex min-w-0 flex-col-reverse justify-end', i === figures.length - 1 && 'col-span-2 sm:col-span-1')}>
            <dt className="mt-1 text-ink-muted">{label}</dt>
            <dd className="font-display text-display-md text-ink">{count(value)}</dd>
          </div>
        ))}
      </dl>
      {stats.trips.length > 0 && <Charts stats={stats} />}
      {stats.countries.length > 0 && <Countries stats={stats} />}
      {stats.years.length > 0 && <Years stats={stats} />}
      <details className="max-w-2xl text-ink-muted">
        <summary className="cursor-pointer font-medium text-ink">How this is counted</summary>
        <ul className="mt-3 list-disc space-y-1.5 pl-5">
          <li>A trip counts for everyone on it, once it’s over. Cancelled trips don’t count.</li>
          <li>A day counts once, even if two trips overlap.</li>
          <li>Distance is the straight line from place to place along each trip’s route. The way there and back home isn’t included, so you really went further.</li>
          {totals.kmIsPartial && <li>Some of your places were typed by hand, so we don’t know where they are. They count as places, but not for countries or distance.</li>}
          <li>A trip over New Year belongs to the year it started. Its days are split.</li>
        </ul>
      </details>
    </>
  )
}

function Charts({ stats }: { stats: Statistics }) {
  const [measure, setMeasure] = useState<Measure>('days')
  const years = yearColumns(stats, measure)
  const every = Math.ceil(years.length / 6)
  return (
    <div className="grid gap-x-12 gap-y-10 border-b border-line py-10 lg:grid-cols-2">
      <section aria-labelledby="by-year" className="min-w-0">
        <div className="mb-5 flex flex-wrap items-center justify-between gap-3">
          <h2 id="by-year" className="font-medium text-ink">
            Year by year
          </h2>
          <fieldset className="flex gap-4 text-sm">
            <legend className="sr-only">Show</legend>
            {(Object.keys(measures) as Measure[]).map((m) => (
              <label key={m} className="flex min-h-6 cursor-pointer items-center gap-1.5 text-ink">
                <input type="radio" name="measure" checked={measure === m} onChange={() => setMeasure(m)} className="accent-forest" />
                {measures[m].label}
              </label>
            ))}
          </fieldset>
        </div>
        <Columns columns={years} format={measures[measure].format} caption={`${measures[measure].label} by year`} head={['Year', measures[measure].head]} showLabel={(i) => (years.length - 1 - i) % every === 0} />
      </section>
      <section aria-labelledby="by-month" className="min-w-0">
        <h2 id="by-month" className="mb-5 flex min-h-6 items-center font-medium text-ink">
          Days away by month, over all years
        </h2>
        <Columns columns={monthColumns(stats.daysByMonth)} format={measures.days.format} caption="Days away by month" head={['Month', 'Days']} />
      </section>
    </div>
  )
}

const few = 10

function Countries({ stats }: { stats: Statistics }) {
  const [all, setAll] = useState(false)
  const shown = all ? stats.countries : stats.countries.slice(0, few)
  return (
    <section aria-labelledby="countries" className="border-b border-line py-10">
      <div className="flex flex-wrap items-baseline justify-between gap-3">
        <h2 id="countries" className="font-display text-display-sm text-ink">
          {plural(stats.totals.countries, 'country', 'countries')}
          {stats.totals.continents > 1 && ` on ${stats.totals.continents} continents`}
        </h2>
        <Link to="/map" className="text-forest underline underline-offset-4">
          See the map
        </Link>
      </div>
      <table className="mt-5 w-full text-left">
        <thead>
          <tr className="border-b border-line-strong text-sm text-ink-muted">
            <th scope="col" className="py-2 font-medium">Country</th>
            <th scope="col" className="py-2 text-right font-medium">Places</th>
            <th scope="col" className="py-2 text-right font-medium">Trips</th>
            <th scope="col" className="py-2 text-right font-medium">First visit</th>
          </tr>
        </thead>
        <tbody>
          {shown.map((c) => (
            <tr key={c.name} className="border-b border-line text-ink tabular-nums">
              <th scope="row" className="py-2.5 pr-3 font-normal [overflow-wrap:anywhere]">{c.name}</th>
              <td className="py-2.5 text-right">{c.places}</td>
              <td className="py-2.5 text-right">{c.trips}</td>
              <td className="py-2.5 text-right">{c.firstYear ?? <span className="text-ink-muted">not known</span>}</td>
            </tr>
          ))}
        </tbody>
      </table>
      {stats.countries.length > few && !all && (
        <Button variant="secondary" className="mt-4" onClick={() => setAll(true)}>
          Show all {stats.countries.length}
        </Button>
      )}
    </section>
  )
}

/** The travels in order, newest first; each year opens its own page. */
function Years({ stats }: { stats: Statistics }) {
  return (
    <section aria-labelledby="years" className="py-10">
      <h2 id="years" className="font-display text-display-sm text-ink">
        Your years
      </h2>
      <ol className="mt-5 divide-y divide-line border-y border-line">
        {stats.years.map((y) => {
          const trips = stats.trips.filter((t) => t.startDate.startsWith(`${y.year}-`))
          return (
            <li key={y.year} className="grid gap-x-8 gap-y-3 py-6 sm:grid-cols-[9rem_1fr]">
              <h3>
                <Link to={`/stats/${y.year}`} className="group inline-flex items-center gap-2 font-display text-display-sm text-ink underline-offset-4 hover:underline">
                  {y.year}
                  <ArrowRight className="size-4 text-ink-muted" aria-hidden />
                  <span className="sr-only">in review</span>
                </Link>
              </h3>
              {trips.length > 0 ? (
                <ul className="min-w-0 space-y-3">
                  {trips.map((t) => (
                    <li key={t.id}>
                      <Link to={`/trips/${t.id}`} className="font-medium text-ink underline-offset-4 [overflow-wrap:anywhere] hover:underline">
                        {t.title}
                      </Link>
                      <p className="text-sm text-ink-muted [overflow-wrap:anywhere]">
                        {formatDateRange(t.startDate, t.endDate)}
                        {t.places.length > 0 && `: ${t.places.join(', ')}`}
                      </p>
                    </li>
                  ))}
                </ul>
              ) : (
                <p className="text-ink-muted">{withoutTrips(y)}</p>
              )}
            </li>
          )
        })}
      </ol>
    </section>
  )
}
