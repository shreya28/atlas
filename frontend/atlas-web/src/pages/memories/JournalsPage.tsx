import { NotebookPen, Plus } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { CollectionDialog } from '@/components/memories/CollectionDialog'
import { Cover } from '@/components/memories/MediaGrid'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useJournals, visibilityWords, type JournalSummary } from '@/lib/memories'
import { formatDate, formatDateRange } from '@/lib/trips'

export function JournalsPage() {
  const journals = useJournals()
  const navigate = useNavigate()
  const [adding, setAdding] = useState(false)
  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-display text-display-md text-ink">Travel journal</h1>
          <p className="mt-2 max-w-xl text-lg text-ink-muted">Write about your journeys while they are still fresh. A journal is yours alone until you share it with a trip.</p>
        </div>
        <Button onClick={() => setAdding(true)}>
          <Plus aria-hidden />
          New journal
        </Button>
      </div>
      <CollectionDialog kind="journal" open={adding} onOpenChange={setAdding} onSaved={(id) => navigate(`/journal/${id}`)} />
      <div className="mt-8">
        {journals.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : journals.isError ? (
          <LoadError title="Your journals couldn’t be loaded" error={journals.error} onRetry={() => journals.refetch()} />
        ) : journals.data.length === 0 ? (
          <EmptyState icon={<NotebookPen className="size-6 text-forest" aria-hidden />} title="No journals yet">
            Start one for a trip, or for no trip at all. A few lines a day are enough.
          </EmptyState>
        ) : (
          <ul aria-label="Journals" className="space-y-3">
            {journals.data.map((j) => (
              <JournalRow key={j.id} journal={j} />
            ))}
          </ul>
        )}
      </div>
    </div>
  )
}

function JournalRow({ journal: j }: { journal: JournalSummary }) {
  return (
    <li>
      <article className="relative flex gap-4 overflow-hidden rounded-lg border border-line bg-raised transition-colors hover:border-line-strong sm:gap-6">
        <Cover id={j.coverId} className="w-28 shrink-0 self-stretch sm:w-44" />
        <div className="min-w-0 py-5 pr-5">
          <h2 className="font-display text-display-sm text-ink [overflow-wrap:anywhere]">
            <Link to={`/journal/${j.id}`} className="after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none">
              {j.title}
            </Link>
          </h2>
          <p className="mt-1 text-ink-muted">
            {j.entries === 0 ? 'No entries yet' : `${j.entries === 1 ? '1 entry' : `${j.entries} entries`}, ${j.from === j.to ? formatDate(j.from!) : formatDateRange(j.from!, j.to!)}`}
          </p>
          <p className="mt-2 text-sm text-ink-muted">{visibilityWords(j)}</p>
        </div>
      </article>
    </li>
  )
}
