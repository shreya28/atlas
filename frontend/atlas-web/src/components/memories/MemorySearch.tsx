import { NotebookPen, Search, X } from 'lucide-react'
import { useId, useState, type SyntheticEvent } from 'react'
import { Link } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { MediaTile } from '@/components/memories/MediaGrid'
import { MediaViewer } from '@/components/memories/MediaViewer'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { describeMedia, useMemorySearch, type MediaItem } from '@/lib/memories'
import { formatDate } from '@/lib/trips'

/** Asks on Enter, not while typing: a question makes sense only when it is finished. */
export function MemorySearchBox({ term, onSearch }: { term: string; onSearch: (term: string) => void }) {
  const id = useId()
  const [text, setText] = useState(term)
  const submit = (e: SyntheticEvent) => {
    e.preventDefault()
    onSearch(text.trim())
  }
  return (
    <form role="search" onSubmit={submit} className="mt-6 max-w-2xl">
      <label htmlFor={id} className="block text-sm font-medium text-ink">
        Search your memories
      </label>
      <div className="mt-1.5 flex gap-2">
        <input
          id={id}
          type="search"
          value={text}
          onChange={(e) => {
            setText(e.target.value)
            if (e.target.value === '') onSearch('') // The little cross in the field ends the search too.
          }}
          maxLength={200}
          autoComplete="off"
          aria-describedby={`${id}-hint`}
          className="h-11 w-full min-w-0 rounded-md border border-line-strong bg-raised px-3 text-base text-ink transition-colors hover:border-ink-faint"
        />
        <Button type="submit" className="h-11 shrink-0" disabled={text.trim() === ''}>
          <Search aria-hidden />
          Search
        </Button>
      </div>
      <p id={`${id}-hint`} className="mt-1.5 text-sm text-ink-muted">
        Describe it your way, such as “the night we slept in the desert”. Looks through your journal, captions and places on Atlas’s own computers.
      </p>
    </form>
  )
}

export function MemoryResults({ term, onClear }: { term: string; onClear: () => void }) {
  const search = useMemorySearch(term)
  const [open, setOpen] = useState<string | null>(null)
  const items = search.data?.items ?? []
  const media = items.flatMap((i) => (i.media ? [i.media] : []))
  return (
    <section aria-label="Search results" className="mt-8">
      <div className="flex min-h-8 flex-wrap items-center justify-between gap-3 border-b border-line pb-3">
        <p className="text-sm text-ink-muted" aria-live="polite">
          {search.isPending ? 'Searching…' : search.isError ? '' : items.length < 2 ? `${items.length} ${items.length === 1 ? 'memory' : 'memories'}` : `${items.length} memories, best match first`}
        </p>
        <Button variant="ghost" size="sm" onClick={onClear}>
          <X aria-hidden />
          Clear search
        </Button>
      </div>
      {search.data && !search.data.byMeaning && (
        <p role="status" className="mt-4 text-sm text-ink-muted">
          Only memories with the same words are shown. Searching by meaning isn’t available at the moment.
        </p>
      )}
      <div className="mt-4">
        {search.isPending ? (
          <Skeleton className="h-48 w-full" />
        ) : search.isError ? (
          <LoadError title="Your memories couldn’t be searched" error={search.error} onRetry={() => search.refetch()} />
        ) : items.length === 0 ? (
          <EmptyState title="Nothing found">
            Try other words, or a place or month. Photos are found by their caption and place, so ones without either don’t show up.
          </EmptyState>
        ) : (
          <ol aria-label="Memories found" className="divide-y divide-line">
            {items.map(({ date, media: m, entry: e }) => (
              <li key={(e ?? m)!.id} className="relative flex gap-4 py-5">
                <span className="flex size-20 shrink-0 items-center justify-center overflow-hidden rounded-md bg-sage-wash text-forest" aria-hidden>
                  {m ? <MediaTile item={m} /> : <NotebookPen className="size-6" />}
                </span>
                <div className="min-w-0">
                  {e ? (
                    <Link to={`/journal/${e.journalId}#entry-${e.id}`} className={target}>
                      {e.title ?? e.place ?? 'Journal entry'}
                    </Link>
                  ) : (
                    <button type="button" onClick={() => setOpen(m!.id)} className={target}>
                      {mediaTitle(m!)}
                    </button>
                  )}
                  <p className="mt-0.5 text-sm text-ink-muted [overflow-wrap:anywhere]">
                    {[formatDate(date), e?.title || m?.caption ? (e ?? m)!.place : null, e?.journalTitle].filter(Boolean).join(', ')}
                  </p>
                  {e?.excerpt && <p className="mt-2 max-w-prose text-ink [overflow-wrap:anywhere]">{e.excerpt}</p>}
                </div>
              </li>
            ))}
          </ol>
        )}
      </div>
      <MediaViewer items={media} openId={open} onOpenChange={setOpen} />
    </section>
  )
}

const target = 'block text-left font-medium text-ink [overflow-wrap:anywhere] after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none focus-visible:after:outline-2 focus-visible:after:outline-focus'

const mediaTitle = (m: MediaItem) => m.caption ?? m.place ?? describeMedia(m)
