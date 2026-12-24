import { ArrowLeft, ArrowRight, Award } from 'lucide-react'
import { Link, useParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Skeleton } from '@/components/ui/skeleton'
import { count, inWords, neighbours, plural, useStatistics, type Statistics, type YearStats } from '@/lib/stats'
import { formatDateRange } from '@/lib/trips'

/** A year in review. The current year says that it isn't over. */
export function YearPage() {
  const year = Number(useParams().year)
  const stats = useStatistics()
  const own = stats.data?.years.find((y) => y.year === year)
  return (
    <div className="mx-auto max-w-4xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/stats" className="inline-flex items-center gap-2 text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Travel statistics
      </Link>
      {stats.isPending ? (
        <Skeleton className="mt-8 h-96 w-full" />
      ) : stats.isError ? (
        <div className="mt-8">
          <LoadError title="This year couldn’t be loaded" error={stats.error} onRetry={() => stats.refetch()} />
        </div>
      ) : own ? (
        <Review stats={stats.data} own={own} />
      ) : (
        <>
          <h1 className="mt-6 font-display text-display-md text-ink">{Number.isInteger(year) ? year : 'Not a year'}</h1>
          <EmptyState className="mt-6" icon={<Award className="size-6 text-forest" aria-hidden />} title="Nothing from this year">
            There are no finished trips, visited places or memories from it.
          </EmptyState>
        </>
      )}
    </div>
  )
}

function Review({ stats, own: y }: { stats: Statistics; own: YearStats }) {
  const trips = stats.trips.filter((t) => t.startDate.startsWith(`${y.year}-`)).reverse()
  const reached = stats.achievements.filter((a) => a.reachedIn === y.year)
  const { before, after } = neighbours(stats.years, y.year)
  const kept = [y.entries > 0 && plural(y.entries, 'journal entry', 'journal entries'), y.media > 0 && plural(y.media, 'photo or video', 'photos and videos')].filter((x): x is string => !!x)
  return (
    <>
      <header className="mt-6 border-b border-line pb-10">
        <h1 className="font-display text-display-lg text-ink">Your {y.year} in travel</h1>
        {y.year === stats.thisYear && <p className="mt-2 text-ink-muted">So far. The year isn’t over.</p>}
        <p className="mt-5 max-w-2xl text-xl leading-relaxed text-ink">{summary(y)}</p>
      </header>

      {trips.length > 0 && (
        <section aria-labelledby="trips" className="border-b border-line py-10">
          <h2 id="trips" className="font-display text-display-sm text-ink">
            {trips.length === 1 ? 'The trip' : 'The trips'}
          </h2>
          <ol className="mt-5 space-y-5">
            {trips.map((t) => (
              <li key={t.id} className="grid gap-x-8 gap-y-1 sm:grid-cols-[11rem_1fr]">
                <span className="text-ink-muted">{formatDateRange(t.startDate, t.endDate)}</span>
                <div className="min-w-0 [overflow-wrap:anywhere]">
                  <Link to={`/trips/${t.id}`} className="font-medium text-ink underline-offset-4 hover:underline">
                    {t.title}
                  </Link>
                  {t.places.length > 0 && <p className="text-ink-muted">{t.places.join(', ')}</p>}
                  {t.id === y.longestTrip?.id && trips.length > 1 && <p className="text-sm text-ink">The longest, at {plural(t.days, 'day')}</p>}
                </div>
              </li>
            ))}
          </ol>
        </section>
      )}

      {y.newCountries.length > 0 && (
        <section aria-labelledby="new" className="border-b border-line py-10">
          <h2 id="new" className="font-display text-display-sm text-ink">
            New to you
          </h2>
          <p className="mt-3 text-lg text-ink">{inWords(y.newCountries)}</p>
        </section>
      )}

      {kept.length > 0 && (
        <section aria-labelledby="kept" className="border-b border-line py-10">
          <h2 id="kept" className="font-display text-display-sm text-ink">
            What you kept
          </h2>
          <p className="mt-3 text-lg text-ink">{inWords(kept)}</p>
          <p className="mt-2 flex flex-wrap gap-x-6">
            {y.entries > 0 && (
              <Link to="/journal" className="text-forest underline underline-offset-4">
                Open your journals
              </Link>
            )}
            {y.media > 0 && (
              <Link to="/memories" className="text-forest underline underline-offset-4">
                Open your memories
              </Link>
            )}
          </p>
        </section>
      )}

      {reached.length > 0 && (
        <section aria-labelledby="reached" className="border-b border-line py-10">
          <h2 id="reached" className="font-display text-display-sm text-ink">
            Achievements
          </h2>
          <ul className="mt-4 grid gap-3 sm:grid-cols-2">
            {reached.map((a) => (
              <li key={a.code} className="flex items-start gap-3">
                <Award className="mt-0.5 size-5 shrink-0 text-terracotta" aria-hidden />
                <span>
                  <span className="block font-medium text-ink">{a.title}</span>
                  <span className="block text-sm text-ink-muted">{a.description}</span>
                </span>
              </li>
            ))}
          </ul>
        </section>
      )}

      <nav aria-label="Other years" className="flex justify-between gap-4 py-8">
        {before ? (
          <Link to={`/stats/${before}`} className="inline-flex items-center gap-2 font-medium text-ink underline-offset-4 hover:underline">
            <ArrowLeft className="size-4" aria-hidden /> {before}
          </Link>
        ) : (
          <span />
        )}
        {after && (
          <Link to={`/stats/${after}`} className="inline-flex items-center gap-2 font-medium text-ink underline-offset-4 hover:underline">
            {after} <ArrowRight className="size-4" aria-hidden />
          </Link>
        )}
      </nav>
    </>
  )
}

function summary(y: YearStats): string {
  const parts: string[] = []
  if (y.trips > 0) parts.push(`You finished ${plural(y.trips, 'trip')} and were away for ${plural(y.days, 'day')}.`)
  else if (y.days > 0) parts.push(`You were away for ${plural(y.days, 'day')}, at the end of a trip from the year before.`)
  if (y.places > 0) parts.push(`You visited ${plural(y.places, 'place')}${y.countries > 0 ? ` in ${plural(y.countries, 'country', 'countries')}` : ''}.`)
  if (y.km > 0) parts.push(`Between them lay ${count(y.km)} km in a straight line.`)
  return parts.join(' ') || 'No trips this year, but you kept some memories.'
}
