import { ArrowLeft, ExternalLink, Luggage, Sparkles } from 'lucide-react'
import { Link, useParams } from 'react-router'
import { GuidesHere } from '@/components/community/GuidesHere'
import { CollectionPicker } from '@/components/destinations/CollectionPicker'
import { PlaceCard, PlaceGrid } from '@/components/destinations/PlaceCard'
import { SaveButton } from '@/components/destinations/SaveButton'
import { SeasonStrip } from '@/components/destinations/SeasonStrip'
import { SightsNearby } from '@/components/destinations/SightsNearby'
import { VisitedButton } from '@/components/destinations/VisitedButton'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { PlaceOutlook } from '@/components/outlook/PlaceOutlook'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { ApiError } from '@/lib/api'
import { budgetTiers, describeMonths, formatCoordinates, formatDistance, styleLabel, useCurrentMonth, useDestination } from '@/lib/destinations'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'

export function DestinationPage() {
  const { slug = '' } = useParams()
  const detail = useDestination(slug)
  const { data: session } = useSession()
  const unit = session?.user?.preferences.distanceUnit ?? 'km'
  const now = useCurrentMonth()

  if (detail.isPending) return <DetailSkeleton />
  if (detail.isError) {
    const notFound = detail.error instanceof ApiError && detail.error.status === 404
    return (
      <Shell>
        {notFound ? (
          <EmptyState
            title="We couldn’t find that place"
            action={
              <Button asChild>
                <Link to="/destinations">Search destinations</Link>
              </Button>
            }
          >
            The link may be mistyped, or the place may have left the catalogue.
          </EmptyState>
        ) : (
          <LoadError title="This place couldn’t be loaded" error={detail.error} onRetry={() => detail.refetch()} />
        )}
      </Shell>
    )
  }

  const { place, nearby, sources, inMyCollections, currency, visited } = detail.data
  const tier = budgetTiers[place.budgetLevel]
  const goodNow = place.bestMonths.includes(now)

  return (
    <Shell>
      <article>
        <header className="border-b border-line pb-8">
          <p className="text-sm tracking-wide text-ink-faint tabular-nums">{formatCoordinates(place.latitude, place.longitude)}</p>
          <h1 className="mt-2 font-display text-display-lg text-ink [overflow-wrap:anywhere]">{place.name}</h1>
          <p className="mt-2 text-lg text-ink-muted">
            {place.kind[0].toUpperCase() + place.kind.slice(1)} in {place.countryName}, {place.continent}
          </p>
          <p className="mt-5 max-w-2xl text-xl leading-relaxed text-ink">{place.summary}</p>
          <div className="mt-7 flex flex-wrap gap-3">
            <SaveButton slug={place.slug} name={place.name} saved={place.isSaved} variant="full" />
            <CollectionPicker slug={place.slug} name={place.name} inCollections={inMyCollections} />
            <VisitedButton slug={place.slug} name={place.name} visited={visited} />
            <Button asChild variant="secondary">
              <Link to={`/trips/new?place=${encodeURIComponent(place.slug)}`}>
                <Luggage aria-hidden /> Plan a trip here
              </Link>
            </Button>
            <Button asChild variant="secondary">
              <Link to={`/planner?place=${encodeURIComponent(place.slug)}`}>
                <Sparkles aria-hidden /> Get a day-by-day plan
              </Link>
            </Button>
          </div>
          {inMyCollections.length > 0 && (
            <p className="mt-3 text-sm text-ink-muted">
              In your collection{inMyCollections.length > 1 ? 's' : ''}{' '}
              {inMyCollections.map((c, i) => (
                <span key={c.id}>
                  {i > 0 && ', '}
                  <Link to={`/bucket-list/${c.id}`} className="text-forest underline-offset-4 hover:underline">
                    {c.name}
                  </Link>
                </span>
              ))}
            </p>
          )}
        </header>

        <div className="grid gap-10 py-10 lg:grid-cols-[minmax(0,1fr)_18rem]">
          <section aria-labelledby="when">
            <h2 id="when" className="font-display text-display-sm text-ink">
              When to go
            </h2>
            <p className="mt-2 text-ink-muted">
              {describeMonths(place.bestMonths)}.{' '}
              <span className={cn(goodNow ? 'text-forest' : 'text-ink-muted')}>
                {goodNow ? 'This month is one of them.' : 'This month is outside the best season.'}
              </span>
            </p>
            <SeasonStrip months={place.bestMonths} size="lg" className="mt-5 max-w-xl" />
          </section>

          <dl className="space-y-5 text-sm lg:border-l lg:border-line lg:pl-8">
            <div>
              <dt className="text-ink-muted">Budget</dt>
              <dd className="mt-0.5 text-base font-medium text-ink">{tier?.label}</dd>
              <dd className="text-ink-muted">{tier?.hint}</dd>
            </div>
            <div>
              <dt className="text-ink-muted">Good for</dt>
              <dd className="mt-1.5 flex flex-wrap gap-1.5">
                {place.styles.map((s) => (
                  <Link key={s} to={`/destinations?style=${s}`} className="rounded-full border border-line-strong px-2.5 py-1 text-ink hover:bg-surface">
                    {styleLabel(s)}
                  </Link>
                ))}
              </dd>
            </div>
            {currency && (
              <div>
                <dt className="text-ink-muted">Currency</dt>
                <dd className="mt-0.5 text-base text-ink">{currency}</dd>
              </div>
            )}
          </dl>
        </div>

        <PlaceOutlook key={place.slug} place={place} currency={currency} />
        <SightsNearby place={place} unit={unit} />
        <GuidesHere place={{ slug: place.slug, name: place.name }} />

        {nearby.length > 0 && (
          <section aria-labelledby="nearby" className="mt-12 border-t border-line pt-10">
            <h2 id="nearby" className="font-display text-display-sm text-ink">
              Closest in the catalogue
            </h2>
            <p className="mt-2 text-ink-muted">Straight-line distance from {place.name}, not travel time.</p>
            <PlaceGrid className="mt-6 xl:grid-cols-2 2xl:grid-cols-4">
              {nearby.map((n) => (
                <div key={n.place.slug} className="flex flex-col">
                  <p className="mb-2 text-sm font-medium text-ink tabular-nums">{formatDistance(n.distanceKm, unit)} away</p>
                  <PlaceCard place={n.place} className="flex-1" />
                </div>
              ))}
            </PlaceGrid>
          </section>
        )}

        <footer className="mt-12 border-t border-line pt-6 text-sm text-ink-muted">
          <h2 className="font-medium text-ink">Sources</h2>
          <ul className="mt-2 space-y-1" aria-label="Sources">
            {sources.map((s) => (
              <li key={s.covers}>
                {s.covers}:{' '}
                {s.url ? (
                  <a href={s.url} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 text-forest underline-offset-4 hover:underline">
                    {s.source}
                    <ExternalLink className="size-3.5" aria-hidden />
                    <span className="sr-only">(opens in a new tab)</span>
                  </a>
                ) : (
                  s.source
                )}
                {s.licence && `, ${s.licence}`}
              </li>
            ))}
          </ul>
        </footer>
      </article>
    </Shell>
  )
}

function Shell({ children }: { children: React.ReactNode }) {
  return (
    <div className="mx-auto max-w-6xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/destinations" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> All destinations
      </Link>
      {children}
    </div>
  )
}

function DetailSkeleton() {
  return (
    <Shell>
      <div data-testid="destination-loading">
        <Skeleton className="h-4 w-40" />
        <Skeleton className="mt-4 h-14 w-2/3" />
        <Skeleton className="mt-3 h-5 w-1/3" />
        <Skeleton className="mt-6 h-6 w-full max-w-2xl" />
        <Skeleton className="mt-2 h-6 w-4/5 max-w-2xl" />
      </div>
    </Shell>
  )
}
