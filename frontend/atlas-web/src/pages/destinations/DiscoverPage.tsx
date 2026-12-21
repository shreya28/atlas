import { ArrowRight } from 'lucide-react'
import { Link } from 'react-router'
import { PlaceCard, PlaceCardSkeleton } from '@/components/destinations/PlaceCard'
import { LoadError } from '@/components/destinations/States'
import { Skeleton } from '@/components/ui/skeleton'
import { monthNames, searchQueryString, styleLabel, useDestinationFilters, useDestinationRow, type SearchParams, useCurrentMonth } from '@/lib/destinations'
import { useSession } from '@/lib/session'

const ROW = 4

/**
 * Starting points rather than a feed: what is in season now, what suits the person's travel styles,
 * and the catalogue by continent. No "trending" row: Atlas has no honest signal for it yet.
 */
export function DiscoverPage() {
  const { data: session } = useSession()
  const month = useCurrentMonth()
  const next = (month % 12) + 1
  const styles = session?.user?.preferences.travelStyles.slice(0, 2) ?? []

  return (
    <div className="mx-auto max-w-7xl px-5 py-10 sm:px-8 lg:py-14">
      <header className="max-w-3xl">
        <h1 className="font-display text-display-lg text-ink">Discover</h1>
        <p className="mt-3 text-lg text-ink-muted">
          Where to next: places at their best in {monthNames[month - 1]}
          {styles.length > 0 ? ', picks for the way you like to travel' : ''}, and the whole catalogue by continent.
        </p>
      </header>

      <Row title={`Good in ${monthNames[month - 1]}`} params={{ month, sort: 'name' }} />
      {styles.map((s) => (
        <Row key={s} title={`For ${styleLabel(s).toLowerCase()}`} params={{ styles: [s], month, sort: 'name' }} fallback={{ styles: [s], sort: 'name' }} />
      ))}
      {styles.length === 0 && <Row title="Easy on the budget" params={{ budget: 1, sort: 'name' }} />}
      <Row title={`Coming into season in ${monthNames[next - 1]}`} params={{ month: next, sort: 'budget' }} />
      <Continents />
    </div>
  )
}

/** A row of places. When the filtered row is empty (say, no beach places in season), shows the broader fallback. */
function Row({ title, params, fallback }: { title: string; params: SearchParams; fallback?: SearchParams }) {
  const primary = useDestinationRow({ ...params, limit: ROW })
  const useFallback = fallback !== undefined && primary.data?.total === 0
  const secondary = useDestinationRow({ ...fallback, limit: ROW }, useFallback)
  const query = useFallback ? secondary : primary
  const shown = useFallback ? fallback : params
  const total = query.data?.total ?? 0

  return (
    <section className="mt-14" aria-label={title}>
      <div className="flex items-baseline justify-between gap-4 border-b border-line pb-3">
        <h2 className="font-display text-display-sm text-ink">{title}</h2>
        {total > ROW && (
          <Link to={`/destinations${searchQueryString({ ...shown, sort: undefined })}`} className="inline-flex shrink-0 items-center gap-1 text-sm font-medium text-forest underline-offset-4 hover:underline">
            See all {total}
            <ArrowRight className="size-4" aria-hidden />
          </Link>
        )}
      </div>
      {useFallback && <p className="mt-3 text-sm text-ink-muted">None are in season this month, so here are the best of them for later in the year.</p>}
      <div className="mt-5">
        {query.isPending ? (
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {Array.from({ length: ROW }, (_, i) => (
              <PlaceCardSkeleton key={i} />
            ))}
          </div>
        ) : query.isError ? (
          <LoadError title={`“${title}” couldn’t be loaded`} error={query.error} onRetry={() => query.refetch()} />
        ) : query.data.items.length === 0 ? (
          <p className="text-ink-muted">Nothing in the catalogue fits this yet.</p>
        ) : (
          <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
            {query.data.items.map((p) => (
              <PlaceCard key={p.slug} place={p} />
            ))}
          </div>
        )}
      </div>
    </section>
  )
}

function Continents() {
  const filters = useDestinationFilters()
  return (
    <section className="mt-14" aria-labelledby="by-continent">
      <h2 id="by-continent" className="border-b border-line pb-3 font-display text-display-sm text-ink">
        By continent
      </h2>
      {filters.isPending ? (
        <div className="mt-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          {Array.from({ length: 6 }, (_, i) => (
            <Skeleton key={i} className="h-20" />
          ))}
        </div>
      ) : filters.isError ? (
        <LoadError className="mt-5" title="Continents couldn’t be loaded" error={filters.error} onRetry={() => filters.refetch()} />
      ) : (
        <ul className="mt-5 grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          {filters.data.continents.map((c) => {
            const countries = filters.data.countries.filter((x) => x.continent === c)
            const places = countries.reduce((n, x) => n + x.places, 0)
            return (
              <li key={c}>
                <Link to={`/destinations?continent=${encodeURIComponent(c)}`} className="flex h-full items-center justify-between gap-4 rounded-lg border border-line bg-raised px-5 py-4 hover:border-line-strong">
                  <span>
                    <span className="block font-display text-xl text-ink">{c}</span>
                    <span className="text-sm text-ink-muted">
                      {places} {places === 1 ? 'place' : 'places'} in {countries.length} {countries.length === 1 ? 'country' : 'countries'}
                    </span>
                  </span>
                  <ArrowRight className="size-5 text-ink-faint" aria-hidden />
                </Link>
              </li>
            )
          })}
        </ul>
      )}
    </section>
  )
}
