import { Images, NotebookPen, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useSearchParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { SelectField } from '@/components/forms/fields'
import { CollectionDialog } from '@/components/memories/CollectionDialog'
import { Cover, MediaGrid } from '@/components/memories/MediaGrid'
import { MemoryResults, MemorySearchBox } from '@/components/memories/MemorySearch'
import { MediaViewer } from '@/components/memories/MediaViewer'
import { UploadPanel } from '@/components/memories/UploadPanel'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { byMonth, monthOf, useAlbums, useTimeline, useTripChoices, visibilityWords, type TimelineItem } from '@/lib/memories'
import { formatBytes, formatDate } from '@/lib/trips'
import { cn } from '@/lib/utils'

export function MemoriesPage() {
  const [params] = useSearchParams()
  const albums = params.get('view') === 'albums'
  const [term, setTerm] = useState('')
  const [round, setRound] = useState(0) // A new box, emptied, after "Clear search".
  return (
    <div className="mx-auto max-w-6xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Travel memories</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">Your photos and videos, by day and by trip. Only you can see them, unless you put one in a journal or album that you share.</p>
      <MemorySearchBox key={round} term={term} onSearch={setTerm} />
      {term ? (
        <MemoryResults
          key={term}
          term={term}
          onClear={() => {
            setTerm('')
            setRound(round + 1)
          }}
        />
      ) : (
        <Browse albums={albums} />
      )}
    </div>
  )
}

function Browse({ albums }: { albums: boolean }) {
  return (
    <>
      <nav aria-label="Memories" className="mt-8 flex gap-6 border-b border-line">
        {[
          { label: 'Timeline', to: '/memories', current: !albums },
          { label: 'Albums', to: '/memories?view=albums', current: albums },
        ].map((t) => (
          <Link
            key={t.label}
            to={t.to}
            aria-current={t.current ? 'page' : undefined}
            className={cn('-mb-px border-b-2 px-1 pb-3 font-medium', t.current ? 'border-forest text-ink' : 'border-transparent text-ink-muted hover:text-ink')}
          >
            {t.label}
          </Link>
        ))}
      </nav>
      <div className="mt-8">{albums ? <Albums /> : <Timeline />}</div>
    </>
  )
}

function Timeline() {
  const trips = useTripChoices()
  const [tripId, setTripId] = useState('')
  const timeline = useTimeline(tripId)
  const [open, setOpen] = useState<string | null>(null)
  const items = timeline.data?.pages.flatMap((p) => p.items) ?? []
  const media = items.flatMap((i) => (i.media ? [i.media] : []))
  const storage = timeline.data?.pages[0]?.storage
  return (
    <>
      <UploadPanel />
      {trips.length > 0 && (
        <SelectField label="Show" value={tripId} onChange={(e) => setTripId(e.target.value)} className="mt-8 max-w-xs">
          <option value="">Everything</option>
          {trips.map((t) => (
            <option key={t.id} value={t.id}>
              {t.title}
            </option>
          ))}
        </SelectField>
      )}
      <div className="mt-8">
        {timeline.isPending ? (
          <Skeleton className="h-64 w-full" />
        ) : timeline.isError ? (
          <LoadError title="Your memories couldn’t be loaded" error={timeline.error} onRetry={() => timeline.refetch()} />
        ) : items.length === 0 ? (
          <EmptyState icon={<Images className="size-6 text-forest" aria-hidden />} title={tripId ? 'Nothing from this trip yet' : 'No memories yet'}>
            Add a few photos from your last trip. They sort themselves by the day they were taken.
          </EmptyState>
        ) : (
          <div className="space-y-10">
            {byMonth(items).map((g) => (
              <Month key={g.month} month={g.month} items={g.items} onOpen={setOpen} />
            ))}
          </div>
        )}
        {timeline.hasNextPage && (
          <Button variant="secondary" className="mt-8" disabled={timeline.isFetchingNextPage} onClick={() => timeline.fetchNextPage()}>
            Show older memories
          </Button>
        )}
      </div>
      {storage && storage.usedBytes > 0 && (
        <p className="mt-10 text-sm text-ink-muted">
          Your memories use {formatBytes(storage.usedBytes)} of {formatBytes(storage.limitBytes)}.
        </p>
      )}
      <MediaViewer items={media} openId={open} onOpenChange={setOpen} />
    </>
  )
}

function Month({ month, items, onOpen }: { month: string; items: TimelineItem[]; onOpen: (id: string) => void }) {
  const name = monthOf(month)
  const media = items.flatMap((i) => (i.media ? [i.media] : []))
  const entries = items.flatMap((i) => (i.entry ? [{ ...i.entry, date: i.date }] : []))
  return (
    <section aria-label={name}>
      <h2 className="font-display text-display-sm text-ink">{name}</h2>
      {entries.length > 0 && (
        <ul aria-label={`Journal entries, ${name}`} className="mt-4 grid gap-3 sm:grid-cols-2">
          {entries.map((e) => (
            <li key={e.id} className="relative rounded-lg border border-line bg-raised p-4 transition-colors hover:border-line-strong">
              <p className="flex items-center gap-1.5 text-sm text-ink-muted">
                <NotebookPen className="size-4 shrink-0" aria-hidden />
                {formatDate(e.date)}, {e.journalTitle}
              </p>
              <Link to={`/journal/${e.journalId}`} className="mt-1 block font-medium text-ink [overflow-wrap:anywhere] after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none">
                {e.title ?? e.place ?? 'Journal entry'}
              </Link>
              {e.excerpt && <p className="mt-1 line-clamp-2 text-sm text-ink-muted [overflow-wrap:anywhere]">{e.excerpt}</p>}
            </li>
          ))}
        </ul>
      )}
      {media.length > 0 && (
        <div className="mt-4">
          <MediaGrid label={`Photos and videos, ${name}`} items={media} onOpen={(m) => onOpen(m.id)} />
        </div>
      )}
    </section>
  )
}

function Albums() {
  const albums = useAlbums()
  const navigate = useNavigate()
  const [adding, setAdding] = useState(false)
  return (
    <>
      <Button onClick={() => setAdding(true)}>
        <Plus aria-hidden />
        New album
      </Button>
      <CollectionDialog kind="album" open={adding} onOpenChange={setAdding} onSaved={(id) => navigate(`/memories/albums/${id}`)} />
      <div className="mt-6">
        {albums.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : albums.isError ? (
          <LoadError title="Your albums couldn’t be loaded" error={albums.error} onRetry={() => albums.refetch()} />
        ) : albums.data.length === 0 ? (
          <EmptyState icon={<Images className="size-6 text-forest" aria-hidden />} title="No albums yet">
            Put your best photos of a trip together, and share them with the people who were there.
          </EmptyState>
        ) : (
          <ul aria-label="Albums" className="grid grid-cols-1 gap-5 sm:grid-cols-2 lg:grid-cols-3">
            {albums.data.map((a) => (
              <li key={a.id} className="relative overflow-hidden rounded-lg border border-line bg-raised transition-colors hover:border-line-strong">
                <Cover id={a.coverId} className="aspect-[3/2] w-full" />
                <div className="p-4">
                  <Link to={`/memories/albums/${a.id}`} className="font-medium text-ink [overflow-wrap:anywhere] after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none">
                    {a.title}
                  </Link>
                  <p className="mt-1 text-sm text-ink-muted">
                    {a.items === 0 ? 'Empty' : a.items === 1 ? '1 item' : `${a.items} items`}. {visibilityWords(a)}
                  </p>
                </div>
              </li>
            ))}
          </ul>
        )}
      </div>
    </>
  )
}
