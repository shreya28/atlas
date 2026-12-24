import { ExternalLink, MapPinned } from 'lucide-react'
import { lazy, Suspense, useCallback, useState } from 'react'
import { Link } from 'react-router'
import { LoadError } from '@/components/destinations/States'
import { Skeleton } from '@/components/ui/skeleton'
import { formatDistance, type DestinationCard } from '@/lib/destinations'
import { sightLine, useSights } from '@/lib/map'
import type { DistanceUnit } from '@/lib/session'

const AtlasMap = lazy(() => import('@/components/map/AtlasMap'))

/** True from the moment the element is within a screen's reach. The map is by far the largest download on the page, and many people never scroll to it. */
function useNear() {
  const [near, setNear] = useState(false)
  const ref = useCallback((element: Element | null) => {
    if (!element) return
    const observer = new IntersectionObserver(
      (entries) => {
        if (!entries.some((e) => e.isIntersecting)) return
        setNear(true)
        observer.disconnect()
      },
      { rootMargin: '300px' },
    )
    observer.observe(element)
    return () => observer.disconnect()
  }, [])
  return { near, ref }
}

/** Notable sights within 25 km (Wikidata), as a list and on a small map. */
export function SightsNearby({ place, unit }: { place: DestinationCard; unit: DistanceUnit }) {
  const sights = useSights(place.slug)
  const { near, ref } = useNear()
  return (
    <section aria-labelledby="sights" className="border-t border-line pt-10">
      <div className="flex flex-wrap items-baseline justify-between gap-3">
        <h2 id="sights" className="font-display text-display-sm text-ink">
          Things to see nearby
        </h2>
        <Link to={`/map?place=${place.slug}`} className="inline-flex items-center gap-1.5 text-sm font-medium text-forest underline-offset-4 hover:underline">
          <MapPinned className="size-4" aria-hidden /> Open on the big map
        </Link>
      </div>
      <p className="mt-2 text-ink-muted">Well-known sights within {formatDistance(25, unit)} of {place.name}, closest first. Distances are straight lines.</p>

      {sights.isPending ? (
        <div className="mt-6 grid gap-6 lg:grid-cols-2" data-testid="sights-loading">
          <Skeleton className="h-72" />
          <div className="space-y-3">
            {Array.from({ length: 5 }, (_, i) => (
              <Skeleton key={i} className="h-12" />
            ))}
          </div>
        </div>
      ) : sights.isError ? (
        <LoadError className="mt-6" title="Sights couldn’t be loaded" error={sights.error} onRetry={() => sights.refetch()} />
      ) : sights.data.sights.length === 0 ? (
        <p className="mt-6 text-ink-muted">We don’t list any sights within this distance yet.</p>
      ) : (
        <div className="mt-6 grid gap-6 lg:grid-cols-2">
          <div ref={ref} className="h-72 lg:h-full lg:min-h-80">
            {near ? (
              <Suspense fallback={<Skeleton className="h-full" />}>
                <AtlasMap
                  className="h-full"
                  label={`Map of ${place.name} and the sights listed beside it`}
                  focus={place}
                  sights={sights.data.sights}
                  fitKey={place.slug}
                />
              </Suspense>
            ) : (
              // Nothing is loading yet, so this one doesn't pulse.
              <div className="h-full rounded-lg border border-line bg-surface" />
            )}
          </div>
          <ol className="divide-y divide-line" aria-label={`Sights near ${place.name}`}>
            {sights.data.sights.map((s) => (
              <li key={s.id} className="flex items-start justify-between gap-4 py-3">
                <div className="min-w-0">
                  <p className="font-medium text-ink">{s.name}</p>
                  <p className="text-sm text-ink-muted">{sightLine(s.kind, s.description)}</p>
                </div>
                <span className="shrink-0 text-sm text-ink tabular-nums">{formatDistance(s.distanceKm, unit)}</span>
              </li>
            ))}
          </ol>
        </div>
      )}
      {sights.data && sights.data.sights.length > 0 && (
        <p className="mt-4 text-sm text-ink-muted">
          Sights from{' '}
          <a href={sights.data.source.url ?? 'https://www.wikidata.org'} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 text-forest underline-offset-4 hover:underline">
            Wikidata <ExternalLink className="size-3.5" aria-hidden />
            <span className="sr-only">(opens in a new tab)</span>
          </a>
          , CC0 1.0. Map data © OpenStreetMap contributors.
        </p>
      )}
    </section>
  )
}
