import { LoaderCircle, Search, X } from 'lucide-react'
import { useEffect, useEffectEvent, useId, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { PlaceCard, PlaceCardSkeleton, PlaceGrid } from '@/components/destinations/PlaceCard'
import { SelectField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { budgetTiers, monthNames, styleLabel, useDestinationFilters, useDestinationSearch, usePlaceSuggestions, type SearchParams } from '@/lib/destinations'
import { cn } from '@/lib/utils'

/** Reads the search from the address bar, so results can be bookmarked, shared and restored with Back. */
function readParams(sp: URLSearchParams): SearchParams {
  const num = (k: string) => (sp.get(k) && Number.isInteger(Number(sp.get(k))) ? Number(sp.get(k)) : undefined)
  const sort = sp.get('sort')
  return {
    q: sp.get('q') ?? undefined,
    budget: num('budget'),
    continent: sp.get('continent') ?? undefined,
    country: sp.get('country') ?? undefined,
    styles: sp.getAll('style'),
    month: num('month'),
    sort: sort === 'name' || sort === 'budget' || sort === 'relevance' ? sort : undefined,
  }
}

function writeParams(p: SearchParams): URLSearchParams {
  const sp = new URLSearchParams()
  if (p.q) sp.set('q', p.q)
  if (p.budget) sp.set('budget', String(p.budget))
  if (p.continent) sp.set('continent', p.continent)
  if (p.country) sp.set('country', p.country)
  for (const s of p.styles ?? []) sp.append('style', s)
  if (p.month) sp.set('month', String(p.month))
  if (p.sort) sp.set('sort', p.sort)
  return sp
}

export function DestinationsPage() {
  const [searchParams, setSearchParams] = useSearchParams()
  const params = useMemo(() => readParams(searchParams), [searchParams])
  // Start from the address bar as it is now, not as last rendered: two quick changes (clear the box, then pick a
  // filter) must not let the second bring back what the first removed.
  const update = (patch: Partial<SearchParams>) =>
    setSearchParams(writeParams({ ...readParams(new URLSearchParams(window.location.search)), ...patch }), { replace: true })
  const filters = useDestinationFilters()
  const results = useDestinationSearch({ ...params, limit: 24 })
  const activeFilters = Boolean(params.budget || params.continent || params.country || params.styles?.length || params.month)

  const countries = filters.data?.countries.filter((c) => !params.continent || c.continent === params.continent) ?? []
  const total = results.data?.pages[0]?.total
  const items = results.data?.pages.flatMap((p) => p.items) ?? []

  return (
    <div className="mx-auto max-w-7xl px-5 py-10 sm:px-8 lg:py-14">
      <header className="max-w-3xl">
        <h1 className="font-display text-display-md text-ink">Destinations</h1>
        <p className="mt-3 text-lg text-ink-muted">
          Search {filters.data ? `${filters.data.total} places` : 'places'} by name, country or what you want to do, then narrow by budget, season and style.
        </p>
      </header>

      <SearchBox value={params.q ?? ''} onChange={(q) => update({ q: q || undefined, sort: undefined })} pending={results.isFetching && !results.isFetchingNextPage} />

      <section aria-label="Filters" className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-5">
        <SelectField label="Continent" value={params.continent ?? ''} onChange={(e) => update({ continent: e.target.value || undefined, country: undefined })}>
          <option value="">Anywhere</option>
          {filters.data?.continents.map((c) => (
            <option key={c} value={c}>
              {c}
            </option>
          ))}
        </SelectField>
        <SelectField label="Country" value={params.country ?? ''} onChange={(e) => update({ country: e.target.value || undefined })} disabled={!filters.data}>
          <option value="">Any country</option>
          {countries.map((c) => (
            <option key={c.code} value={c.code}>
              {c.name} ({c.places})
            </option>
          ))}
        </SelectField>
        <SelectField label="Budget" value={params.budget ?? ''} onChange={(e) => update({ budget: e.target.value ? Number(e.target.value) : undefined })}>
          <option value="">Any budget</option>
          {[1, 2, 3].map((t) => (
            <option key={t} value={t}>
              {t === 1 ? budgetTiers[1].label : `Up to ${budgetTiers[t].label.toLowerCase()}`}
            </option>
          ))}
        </SelectField>
        <SelectField label="When" value={params.month ?? ''} onChange={(e) => update({ month: e.target.value ? Number(e.target.value) : undefined })}>
          <option value="">Any month</option>
          {monthNames.map((m, i) => (
            <option key={m} value={i + 1}>
              Good in {m}
            </option>
          ))}
        </SelectField>
        <SelectField label="Sort by" value={params.sort ?? (params.q ? 'relevance' : 'name')} onChange={(e) => update({ sort: e.target.value as SearchParams['sort'] })}>
          {params.q && <option value="relevance">Best match</option>}
          <option value="name">Name</option>
          <option value="budget">Budget, lowest first</option>
        </SelectField>
      </section>

      <StylePicker
        available={filters.data?.styles ?? []}
        selected={params.styles ?? []}
        onChange={(styles) => update({ styles })}
      />

      <div className="mt-8 flex min-h-8 flex-wrap items-center justify-between gap-3 border-b border-line pb-3">
        <p className="text-sm text-ink-muted" aria-live="polite">
          {total === undefined ? (results.isError ? '' : 'Searching…') : total === 1 ? '1 place' : `${total} places`}
        </p>
        {(activeFilters || params.q) && (
          <Button variant="ghost" size="sm" onClick={() => setSearchParams(new URLSearchParams(), { replace: true })}>
            <X aria-hidden /> Clear search and filters
          </Button>
        )}
      </div>

      <div className="mt-6">
        <h2 className="sr-only">Places</h2>
        {results.isPending ? (
          <PlaceGrid>
            {Array.from({ length: 6 }, (_, i) => (
              <PlaceCardSkeleton key={i} />
            ))}
          </PlaceGrid>
        ) : results.isError && items.length === 0 ? (
          <LoadError title="We couldn’t load destinations" error={results.error} onRetry={() => results.refetch()} />
        ) : items.length === 0 ? (
          <>
          <EmptyState
            title="No places match"
            action={
              <Button variant="secondary" onClick={() => setSearchParams(new URLSearchParams(), { replace: true })}>
                Clear search and filters
              </Button>
            }
          >
            {params.q ? `Nothing matches “${params.q}”${activeFilters ? ' with these filters' : ''}. Check the spelling or try a country or a style, such as “beaches”.` : 'Try fewer filters: each one has to match.'}
          </EmptyState>
          {params.q && !activeFilters && <Suggestions text={params.q} />}
          </>
        ) : (
          <>
            <PlaceGrid>
              {items.map((place) => (
                <PlaceCard key={place.slug} place={place} />
              ))}
            </PlaceGrid>
            {results.hasNextPage && (
              <div className="mt-8 flex justify-center">
                <Button variant="secondary" onClick={() => results.fetchNextPage()} disabled={results.isFetchingNextPage}>
                  {results.isFetchingNextPage && <LoaderCircle className="animate-spin" aria-hidden />}
                  Show more places
                </Button>
              </div>
            )}
            {results.isFetchNextPageError && (
              <p role="alert" className="mt-4 text-center text-sm text-danger">
                More places couldn’t be loaded. {results.error?.message} Try “Show more places” again.
              </p>
            )}
          </>
        )}
      </div>
    </div>
  )
}

/** For descriptions such as “quiet beaches”, which no place has word for word. Stays away when it has nothing to add. */
function Suggestions({ text }: { text: string }) {
  const suggestions = usePlaceSuggestions(text, true)
  const items = suggestions.data?.items ?? []
  if (items.length === 0) return null
  return (
    <section aria-labelledby="suggestions" className="mt-10">
      <h2 id="suggestions" className="font-display text-display-sm text-ink">
        Places that may fit
      </h2>
      <p className="mt-1 text-ink-muted">Chosen because their descriptions come closest to what you typed.</p>
      <div className="mt-5">
        <PlaceGrid>
          {items.map((place) => (
            <PlaceCard key={place.slug} place={place} />
          ))}
        </PlaceGrid>
      </div>
    </section>
  )
}

function SearchBox({ value, onChange, pending }: { value: string; onChange: (v: string) => void; pending: boolean }) {
  const id = useId()
  const [text, setText] = useState(value)
  const [synced, setSynced] = useState(value)
  // Follow outside changes (Back button, "Clear") without an effect that copies props into state.
  if (value !== synced) {
    setSynced(value)
    setText(value)
  }

  // The timer depends only on what was typed: re-renders while results load must not restart it.
  const commit = useEffectEvent((next: string) => {
    if (next !== value) onChange(next)
  })
  useEffect(() => {
    const next = text.trim()
    if (next === '') {
      commit(next) // Clearing the box applies at once.
      return
    }
    const timer = setTimeout(() => commit(next), 250)
    return () => clearTimeout(timer)
  }, [text])

  return (
    <div className="mt-8 max-w-3xl">
      <label htmlFor={id} className="sr-only">
        Search destinations
      </label>
      <div className="relative">
        <Search className="pointer-events-none absolute top-1/2 left-4 size-5 -translate-y-1/2 text-ink-faint" aria-hidden />
        <input
          id={id}
          type="search"
          value={text}
          onChange={(e) => setText(e.target.value)}
          maxLength={100}
          placeholder="Try “Kyoto”, “Kerala”, “islands” or “street food”"
          autoComplete="off"
          className="h-14 w-full rounded-lg border border-line-strong bg-raised pr-12 pl-12 text-lg text-ink placeholder:text-ink-faint hover:border-ink-faint"
        />
        {pending && <LoaderCircle className="absolute top-1/2 right-4 size-5 -translate-y-1/2 animate-spin text-ink-faint" aria-label="Searching" />}
      </div>
    </div>
  )
}

function StylePicker({ available, selected, onChange }: { available: string[]; selected: string[]; onChange: (s: string[]) => void }) {
  if (available.length === 0) return null
  return (
    <fieldset className="mt-5">
      <legend className="text-sm font-medium text-ink">Trip style</legend>
      <p className="text-sm text-ink-muted">Places must match every style you pick.</p>
      <div className="mt-2.5 flex flex-wrap gap-2">
        {available.map((style) => {
          const on = selected.includes(style)
          return (
            <button
              key={style}
              type="button"
              aria-pressed={on}
              onClick={() => onChange(on ? selected.filter((s) => s !== style) : [...selected, style])}
              className={cn(
                'h-9 rounded-full border px-3.5 text-sm transition-colors',
                on ? 'border-forest bg-forest text-on-forest' : 'border-line-strong bg-raised text-ink hover:bg-surface',
              )}
            >
              {styleLabel(style)}
            </button>
          )
        })}
      </div>
    </fieldset>
  )
}
