import { Bookmark, CalendarCheck, Library, MapPinned } from 'lucide-react'
import { Link } from 'react-router'
import { NewCollectionForm } from '@/components/destinations/CollectionPicker'
import { PlaceCard, PlaceCardSkeleton, PlaceGrid } from '@/components/destinations/PlaceCard'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useCollections, useSavedPlaces } from '@/lib/destinations'
import { useVisitedPlaces } from '@/lib/map'

export function BucketListPage() {
  return (
    <div className="mx-auto max-w-7xl px-5 py-10 sm:px-8 lg:py-14">
      <header className="max-w-3xl border-b border-line pb-8">
        <h1 className="font-display text-display-md text-ink">Bucket list</h1>
        <p className="mt-3 text-lg text-ink-muted">The places you want to see one day, your own lists of them, and where you have been. Only you can see these.</p>
        <Link to="/map?layers=saved,visited" className="mt-4 inline-flex items-center gap-1.5 font-medium text-forest underline-offset-4 hover:underline">
          <MapPinned className="size-4" aria-hidden /> See them on the map
        </Link>
      </header>
      <Collections />
      <SavedPlaces />
      <VisitedPlaces />
    </div>
  )
}

function SavedPlaces() {
  const saved = useSavedPlaces()
  return (
    <section aria-labelledby="saved" className="mt-12">
      <h2 id="saved" className="font-display text-display-sm text-ink">
        Saved places{saved.data && saved.data.length > 0 ? <span className="ml-2 text-ink-faint tabular-nums">{saved.data.length}</span> : null}
      </h2>
      <div className="mt-5">
        {saved.isPending ? (
          <PlaceGrid>
            {Array.from({ length: 3 }, (_, i) => (
              <PlaceCardSkeleton key={i} />
            ))}
          </PlaceGrid>
        ) : saved.isError ? (
          <LoadError title="Your saved places couldn’t be loaded" error={saved.error} onRetry={() => saved.refetch()} />
        ) : saved.data.length === 0 ? (
          <EmptyState
            icon={<Bookmark className="size-7 text-sage" strokeWidth={1.5} aria-hidden />}
            title="Nothing saved yet"
            action={
              <Button asChild>
                <Link to="/destinations">Browse destinations</Link>
              </Button>
            }
          >
            Use the bookmark on any place to keep it here.
          </EmptyState>
        ) : (
          <PlaceGrid>
            {saved.data.map((s) => (
              <PlaceCard key={s.place.slug} place={s.place} />
            ))}
          </PlaceGrid>
        )}
      </div>
    </section>
  )
}

function Collections() {
  const collections = useCollections()
  return (
    <section aria-labelledby="collections" className="mt-10">
      <h2 id="collections" className="font-display text-display-sm text-ink">
        Collections
      </h2>
      <p className="mt-1 text-ink-muted">Group places into lists, such as “Monsoon weekends” or “Europe someday”.</p>
      <div className="mt-5">
        {collections.isPending ? (
          <div className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
            {Array.from({ length: 3 }, (_, i) => (
              <Skeleton key={i} className="h-24" />
            ))}
          </div>
        ) : collections.isError ? (
          <LoadError title="Your collections couldn’t be loaded" error={collections.error} onRetry={() => collections.refetch()} />
        ) : (
          <>
            {collections.data.length === 0 ? (
              <p className="flex items-center gap-2 text-ink-muted">
                <Library className="size-5 text-sage" strokeWidth={1.5} aria-hidden /> No collections yet. Start one below.
              </p>
            ) : (
              <ul className="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
                {collections.data.map((c) => (
                  <li key={c.id}>
                    <Link to={`/bucket-list/${c.id}`} className="block h-full rounded-lg border border-line bg-raised px-5 py-4 hover:border-line-strong">
                      <span className="flex items-baseline justify-between gap-3">
                        <span className="min-w-0 truncate font-display text-xl text-ink">{c.name}</span>
                        <span className="shrink-0 text-sm text-ink-muted tabular-nums">
                          {c.placeCount} {c.placeCount === 1 ? 'place' : 'places'}
                        </span>
                      </span>
                      <span className="mt-1 block truncate text-sm text-ink-muted">
                        {c.previewNames.length > 0 ? c.previewNames.join(', ') + (c.placeCount > c.previewNames.length ? ' and more' : '') : 'Empty so far'}
                      </span>
                    </Link>
                  </li>
                ))}
              </ul>
            )}
            <div className="mt-5 max-w-md">
              <NewCollectionForm first={collections.data.length === 0} />
            </div>
          </>
        )}
      </div>
    </section>
  )
}

function VisitedPlaces() {
  const visited = useVisitedPlaces()
  return (
    <section aria-labelledby="visited" className="mt-12">
      <h2 id="visited" className="font-display text-display-sm text-ink">
        Places you’ve been{visited.data && visited.data.length > 0 ? <span className="ml-2 text-ink-faint tabular-nums">{visited.data.length}</span> : null}
      </h2>
      <div className="mt-5">
        {visited.isPending ? (
          <PlaceGrid>
            {Array.from({ length: 3 }, (_, i) => (
              <PlaceCardSkeleton key={i} />
            ))}
          </PlaceGrid>
        ) : visited.isError ? (
          <LoadError title="Your visited places couldn’t be loaded" error={visited.error} onRetry={() => visited.refetch()} />
        ) : visited.data.length === 0 ? (
          <EmptyState icon={<CalendarCheck className="size-7 text-sage" strokeWidth={1.5} aria-hidden />} title="No visits recorded yet">
            Open a place you have been to and choose “I’ve been here”.
          </EmptyState>
        ) : (
          <PlaceGrid>
            {visited.data.map((v) => (
              <PlaceCard key={v.place.slug} place={v.place} extra={<span className="relative z-10 text-sm text-ink-muted tabular-nums">{v.year ?? 'Visited'}</span>} />
            ))}
          </PlaceGrid>
        )}
      </div>
    </section>
  )
}
