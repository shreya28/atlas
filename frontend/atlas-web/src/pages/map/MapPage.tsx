import { ArrowRight, Crosshair, LoaderCircle, Route, X } from 'lucide-react'
import { lazy, Suspense, useMemo, useState } from 'react'
import { Link, useSearchParams } from 'react-router'
import { SelectField } from '@/components/forms/fields'
import type { Bounds } from '@/components/map/AtlasMap'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { budgetTiers, formatDistance, monthNames, styleLabel, useCollections, useDestinationFilters, useSavedPlaces } from '@/lib/destinations'
import { inBounds, sightKinds, useCollectionRoute, useMapPlaces, useNearPoint, useVisitedPlaces, type MapFilters } from '@/lib/map'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'

const AtlasMap = lazy(() => import('@/components/map/AtlasMap'))

type Layer = 'places' | 'saved' | 'visited'

function readFilters(sp: URLSearchParams): MapFilters {
  const num = (k: string) => (sp.get(k) && Number.isInteger(Number(sp.get(k))) ? Number(sp.get(k)) : undefined)
  return { continent: sp.get('continent') ?? undefined, budget: num('budget'), month: num('month'), style: sp.get('style') ?? undefined }
}

/**
 * The world map. Everything drawn on it is also listed in the panel (places in view, the route, what is near
 * the centre), so the map is never the only way to reach a place.
 */
export function MapPage() {
  const [sp, setSp] = useSearchParams()
  const filters = useMemo(() => readFilters(sp), [sp])
  const layers = new Set((sp.get('layers') ?? 'places,saved,visited').split(',').filter(Boolean) as Layer[])
  const routeId = sp.get('route')
  const selected = sp.get('place')
  const { data: session } = useSession()
  const signedIn = session?.authenticated === true
  const unit = session?.user?.preferences.distanceUnit ?? 'km'

  const places = useMapPlaces(filters)
  const options = useDestinationFilters()
  const saved = useSavedPlaces(signedIn)
  const visited = useVisitedPlaces(signedIn)
  const collections = useCollections(signedIn)
  const route = useCollectionRoute(signedIn ? routeId : null)

  const [view, setView] = useState<{ bounds: Bounds; center: { latitude: number; longitude: number } } | null>(null)
  const [nearAt, setNearAt] = useState<{ latitude: number; longitude: number } | null>(null)
  const near = useNearPoint(nearAt)

  const set = (patch: Record<string, string | undefined>) =>
    setSp(
      () => {
        // From the address bar as it is now (see DestinationsPage): quick successive changes must all stick.
        const next = new URLSearchParams(window.location.search)
        for (const [k, v] of Object.entries(patch)) {
          if (v) next.set(k, v)
          else next.delete(k)
        }
        return next
      },
      { replace: true },
    )
  const toggleLayer = (layer: Layer) => {
    const next = new Set(layers)
    if (next.has(layer)) next.delete(layer)
    else next.add(layer)
    set({ layers: [...next].join(',') || 'none' })
  }

  const all = places.data?.places ?? []
  const inView = view ? all.filter((p) => inBounds(p, view.bounds)) : all
  const selectedPlace = all.find((p) => p.slug === selected) ?? saved.data?.find((s) => s.place.slug === selected)?.place ?? visited.data?.find((v) => v.place.slug === selected)?.place
  const filtered = Object.values(filters).some((v) => v !== undefined)
  const fitKey = JSON.stringify([filters, routeId, route.data?.stops.length ?? 0])

  return (
    <div className="lg:grid lg:h-[calc(100dvh-4rem)] lg:grid-cols-[24rem_minmax(0,1fr)] lg:grid-rows-[auto_minmax(0,1fr)]">
      <header className="px-5 pt-8 pb-4 sm:px-8 lg:col-start-1 lg:row-start-1 lg:border-r lg:border-line lg:px-6">
        <h1 className="font-display text-display-md text-ink">Interactive map</h1>
        <p className="mt-2 text-ink-muted">Every place in the catalogue, your bucket list, and where you have been.</p>
      </header>
      <div className="h-[55vh] p-3 sm:p-4 lg:col-start-2 lg:row-span-2 lg:row-start-1 lg:h-full">
        <Suspense fallback={<Skeleton className="h-full w-full rounded-lg" />}>
          <AtlasMap
            className="h-full w-full"
            label="World map of Atlas places. The panel lists the same places."
            places={layers.has('places') ? all : []}
            saved={layers.has('saved') ? saved.data?.map((s) => s.place) : []}
            visited={layers.has('visited') ? visited.data?.map((v) => v.place) : []}
            route={route.data?.stops}
            selected={selected}
            onSelect={(slug) => set({ place: slug })}
            onViewChange={(bounds, center) => setView({ bounds, center })}
            fitKey={fitKey}
          />
        </Suspense>
      </div>

      <aside className="space-y-7 border-line px-5 pt-4 pb-10 sm:px-8 lg:col-start-1 lg:row-start-2 lg:overflow-y-auto lg:border-r lg:px-6" aria-label="Map controls and places">
        {selectedPlace && (
          <section aria-label="Selected place" className="rounded-lg border border-line-strong bg-raised p-4">
            <div className="flex items-start justify-between gap-3">
              <div className="min-w-0">
                <h2 className="font-display text-xl text-ink">{selectedPlace.name}</h2>
                <p className="text-sm text-ink-muted">
                  {options.data?.countries.find((c) => c.code === selectedPlace.countryCode)?.name ?? selectedPlace.countryCode}, {selectedPlace.kind}. {budgetTiers[selectedPlace.budgetLevel]?.label} budget.
                </p>
              </div>
              <Button variant="ghost" size="icon" aria-label="Close" onClick={() => set({ place: undefined })}>
                <X aria-hidden />
              </Button>
            </div>
            <div className="mt-3 flex flex-wrap gap-2">
              <Button asChild size="sm">
                <Link to={`/destinations/${selectedPlace.slug}`}>
                  Open {selectedPlace.name} <ArrowRight aria-hidden />
                </Link>
              </Button>
              <Button size="sm" variant="secondary" onClick={() => setNearAt({ latitude: selectedPlace.latitude, longitude: selectedPlace.longitude })}>
                <Crosshair aria-hidden /> What’s near
              </Button>
            </div>
          </section>
        )}

        <fieldset>
          <legend className="text-sm font-medium text-ink">Show on the map</legend>
          <div className="mt-2 space-y-1.5">
            <LayerToggle on={layers.has('places')} onChange={() => toggleLayer('places')} swatch="bg-forest" label="Catalogue places" count={places.data?.total} />
            {signedIn ? (
              <>
                <LayerToggle on={layers.has('saved')} onChange={() => toggleLayer('saved')} swatch="bg-terracotta" label="Saved" count={saved.data?.length} />
                <LayerToggle on={layers.has('visited')} onChange={() => toggleLayer('visited')} swatch="border-2 border-ink bg-transparent" label="Visited" count={visited.data?.length} />
              </>
            ) : (
              <p className="pt-1 text-sm text-ink-muted">
                <Link to="/sign-in?next=%2Fmap" className="text-forest underline underline-offset-4">
                  Sign in
                </Link>{' '}
                to see the places you saved and visited.
              </p>
            )}
          </div>
        </fieldset>

        <fieldset className="grid grid-cols-2 gap-3">
          <legend className="mb-2 text-sm font-medium text-ink">Filter catalogue places</legend>
          <SelectField label="Continent" value={filters.continent ?? ''} onChange={(e) => set({ continent: e.target.value || undefined })}>
            <option value="">Anywhere</option>
            {options.data?.continents.map((c) => (
              <option key={c}>{c}</option>
            ))}
          </SelectField>
          <SelectField label="Budget" value={filters.budget ?? ''} onChange={(e) => set({ budget: e.target.value || undefined })}>
            <option value="">Any budget</option>
            <option value="1">Shoestring</option>
            <option value="2">Up to moderate</option>
            <option value="3">Up to comfortable</option>
          </SelectField>
          <SelectField label="When" value={filters.month ?? ''} onChange={(e) => set({ month: e.target.value || undefined })}>
            <option value="">Any month</option>
            {monthNames.map((m, i) => (
              <option key={m} value={i + 1}>
                {m}
              </option>
            ))}
          </SelectField>
          <SelectField label="Trip style" value={filters.style ?? ''} onChange={(e) => set({ style: e.target.value || undefined })}>
            <option value="">Any style</option>
            {options.data?.styles.map((s) => (
              <option key={s} value={s}>
                {styleLabel(s)}
              </option>
            ))}
          </SelectField>
          {filtered && (
            <button type="button" className="col-span-2 justify-self-start text-sm text-forest underline-offset-4 hover:underline" onClick={() => set({ continent: undefined, budget: undefined, month: undefined, style: undefined })}>
              Clear filters
            </button>
          )}
        </fieldset>

        {signedIn && (collections.data?.length ?? 0) > 0 && (
          <section aria-labelledby="route-heading">
            <h2 id="route-heading" className="flex items-center gap-2 text-sm font-medium text-ink">
              <Route className="size-4" aria-hidden /> Route
            </h2>
            <SelectField label="Draw a collection as a route" className="mt-2" value={routeId ?? ''} onChange={(e) => set({ route: e.target.value || undefined })}>
              <option value="">No route</option>
              {collections.data?.map((c) => (
                <option key={c.id} value={c.id}>
                  {c.name} ({c.placeCount})
                </option>
              ))}
            </SelectField>
            {routeId && route.isPending && <p className="mt-2 text-sm text-ink-muted">Loading the route…</p>}
            {routeId && route.isError && (
              <p role="alert" className="mt-2 text-sm text-danger">
                The route couldn’t be loaded. {route.error.message}
              </p>
            )}
            {route.data && route.data.stops.length < 2 && <p className="mt-2 text-sm text-ink-muted">A route needs at least two places in the collection.</p>}
            {route.data && route.data.stops.length >= 2 && (
              <>
                <ol className="mt-3 space-y-1.5 text-sm">
                  {route.data.stops.map((s, i) => (
                    <li key={s.slug} className="flex justify-between gap-3">
                      <button type="button" className="min-w-0 truncate text-left text-ink hover:underline" onClick={() => set({ place: s.slug })}>
                        <span className="mr-2 text-ink-faint tabular-nums">{i + 1}</span>
                        {s.name}
                      </button>
                      {s.legKm !== null && <span className="shrink-0 text-ink-muted tabular-nums">+{formatDistance(s.legKm, unit)}</span>}
                    </li>
                  ))}
                </ol>
                <p className="mt-2 text-sm text-ink">
                  {formatDistance(route.data.totalKm, unit)} in straight lines; real journeys are longer.
                </p>
              </>
            )}
          </section>
        )}

        <section aria-labelledby="near-heading">
          <div className="flex items-center justify-between gap-3">
            <h2 id="near-heading" className="text-sm font-medium text-ink">
              Near the centre of the map
            </h2>
            <Button size="sm" variant="secondary" disabled={!view} onClick={() => view && setNearAt({ ...view.center })}>
              <Crosshair aria-hidden /> Look here
            </Button>
          </div>
          {nearAt === null ? (
            <p className="mt-2 text-sm text-ink-muted">Move the map, then look for places and sights within 100 km of its centre.</p>
          ) : near.isPending ? (
            <p className="mt-2 flex items-center gap-2 text-sm text-ink-muted">
              <LoaderCircle className="size-4 animate-spin" aria-hidden /> Looking…
            </p>
          ) : near.isError ? (
            <p role="alert" className="mt-2 text-sm text-danger">
              That search didn’t work. {near.error.message}
            </p>
          ) : near.data.places.length === 0 && near.data.sights.length === 0 ? (
            <p className="mt-2 text-sm text-ink-muted">Nothing from the catalogue within 100 km. Try somewhere else.</p>
          ) : (
            <ul className="mt-3 space-y-1.5 text-sm" aria-label="Near the centre">
              {near.data.places.map((n) => (
                <li key={n.place.slug} className="flex justify-between gap-3">
                  <Link to={`/destinations/${n.place.slug}`} className="min-w-0 truncate text-forest hover:underline">
                    {n.place.name}
                  </Link>
                  <span className="shrink-0 text-ink-muted tabular-nums">{formatDistance(n.distanceKm, unit)}</span>
                </li>
              ))}
              {near.data.sights.slice(0, 8).map((s) => (
                <li key={s.id} className="flex justify-between gap-3">
                  <span className="min-w-0 truncate text-ink">
                    {s.name} <span className="text-ink-faint">({sightKinds[s.kind].toLowerCase()})</span>
                  </span>
                  <span className="shrink-0 text-ink-muted tabular-nums">{formatDistance(s.distanceKm, unit)}</span>
                </li>
              ))}
            </ul>
          )}
        </section>

        <section aria-labelledby="in-view-heading">
          <h2 id="in-view-heading" className="text-sm font-medium text-ink">
            {places.isPending ? 'Places in view' : `${inView.length} ${inView.length === 1 ? 'place' : 'places'} in view`}
          </h2>
          {places.isPending ? (
            <div className="mt-3 space-y-2">
              {Array.from({ length: 5 }, (_, i) => (
                <Skeleton key={i} className="h-5" />
              ))}
            </div>
          ) : places.isError ? (
            <div role="alert" className="mt-2 text-sm text-danger">
              Places couldn’t be loaded. {places.error.message}{' '}
              <button type="button" className="underline" onClick={() => places.refetch()}>
                Try again
              </button>
            </div>
          ) : !layers.has('places') ? (
            <p className="mt-2 text-sm text-ink-muted">Catalogue places are hidden. Turn them on above to list them.</p>
          ) : inView.length === 0 ? (
            <p className="mt-2 text-sm text-ink-muted">{all.length === 0 ? 'No places match these filters.' : 'No places in this part of the map. Zoom out or move it.'}</p>
          ) : (
            <ul className="mt-2 divide-y divide-line text-sm" aria-label="Places in view">
              {[...inView]
                .sort((a, b) => a.name.localeCompare(b.name))
                .map((p) => (
                  <li key={p.slug}>
                    <button
                      type="button"
                      aria-current={p.slug === selected ? 'true' : undefined}
                      onClick={() => set({ place: p.slug })}
                      className={cn('flex w-full justify-between gap-3 py-2 text-left hover:text-forest', p.slug === selected && 'font-medium text-forest')}
                    >
                      <span className="min-w-0 truncate">{p.name}</span>
                      <span className="shrink-0 text-ink-faint">{p.countryCode}</span>
                    </button>
                  </li>
                ))}
            </ul>
          )}
        </section>
      </aside>
    </div>
  )
}

function LayerToggle({ on, onChange, swatch, label, count }: { on: boolean; onChange: () => void; swatch: string; label: string; count?: number }) {
  return (
    <label className="flex cursor-pointer items-center gap-3 rounded-md py-1 text-ink">
      <input type="checkbox" checked={on} onChange={onChange} className="size-4 accent-[var(--forest)]" />
      <span className={cn('size-3 shrink-0 rounded-full', swatch)} aria-hidden />
      <span className="flex-1">{label}</span>
      {count !== undefined && <span className="text-sm text-ink-faint tabular-nums">{count}</span>}
    </label>
  )
}
