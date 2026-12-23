import { ArrowLeft, MapPin, Pencil, Plus, Trash2 } from 'lucide-react'
import { useEffect, useState } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { CollectionDialog } from '@/components/memories/CollectionDialog'
import { EntryDialog } from '@/components/memories/EntryDialog'
import { MediaGrid } from '@/components/memories/MediaGrid'
import { DeleteDialog, MediaViewer } from '@/components/memories/MediaViewer'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useJournal, visibilityWords, type Journal, type JournalEntry } from '@/lib/memories'
import { formatLongDate } from '@/lib/trips'

export function JournalPage() {
  const { id = '' } = useParams()
  const journal = useJournal(id)
  return (
    <div className="mx-auto max-w-3xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/journal" className="inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden />
        Travel journal
      </Link>
      {journal.isPending ? (
        <Skeleton className="mt-6 h-64 w-full" />
      ) : journal.isError ? (
        <LoadError className="mt-6" title="This journal couldn’t be opened" error={journal.error} onRetry={() => journal.refetch()} />
      ) : (
        <JournalView journal={journal.data} />
      )}
    </div>
  )
}

function JournalView({ journal }: { journal: Journal }) {
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'edit' | 'delete' | 'entry' | null>(null)
  const [photo, setPhoto] = useState<string | null>(null)
  const media = journal.entries.flatMap((e) => e.media)
  // From a search result: straight to that entry, once the journal is here.
  const { hash } = useLocation()
  useEffect(() => {
    if (hash) document.getElementById(hash.slice(1))?.scrollIntoView()
  }, [hash])
  return (
    <>
      <header className="mt-5 border-b border-line pb-6">
        <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{journal.title}</h1>
        <p className="mt-2 text-ink-muted">
          {visibilityWords(journal)}
          {journal.trip && journal.visibility === 'private' && `. Trip: ${journal.trip.title}`}
        </p>
        {journal.isMine && (
          <div className="mt-4 flex flex-wrap gap-2">
            <Button onClick={() => setDialog('entry')}>
              <Plus aria-hidden />
              New entry
            </Button>
            <Button variant="secondary" onClick={() => setDialog('edit')}>
              <Pencil aria-hidden />
              Edit journal
            </Button>
            <Button variant="secondary" onClick={() => setDialog('delete')}>
              <Trash2 aria-hidden />
              Delete journal
            </Button>
          </div>
        )}
      </header>

      {journal.entries.length === 0 ? (
        <EmptyState className="mt-8" title="Nothing written yet">
          {journal.isMine ? 'Begin with the first day, or with the moment you remember best.' : `${journal.author} hasn’t written anything here yet.`}
        </EmptyState>
      ) : (
        <div className="divide-y divide-line">
          {journal.entries.map((e) => (
            <Entry key={e.id} journal={journal} entry={e} onPhoto={setPhoto} />
          ))}
        </div>
      )}

      <MediaViewer items={media} openId={photo} onOpenChange={setPhoto} />
      <EntryDialog journal={journal} open={dialog === 'entry'} onOpenChange={(o) => setDialog(o ? 'entry' : null)} />
      <CollectionDialog kind="journal" existing={journal} open={dialog === 'edit'} onOpenChange={(o) => setDialog(o ? 'edit' : null)} onSaved={() => setDialog(null)} />
      <DeleteDialog
        title={`Delete ${journal.title}?`}
        description="Everything written in it is deleted for good. Its photos stay in your memories."
        label="Delete journal"
        path={`/api/v1/journals/${journal.id}`}
        open={dialog === 'delete'}
        onOpenChange={(o) => setDialog(o ? 'delete' : null)}
        onDeleted={() => navigate('/journal', { replace: true })}
      />
    </>
  )
}

function Entry({ journal, entry: e, onPhoto }: { journal: Journal; entry: JournalEntry; onPhoto: (id: string) => void }) {
  const [dialog, setDialog] = useState<'edit' | 'delete' | null>(null)
  const name = e.title ?? formatLongDate(e.date)
  return (
    <article id={`entry-${e.id}`} aria-labelledby={`title-${e.id}`} className="scroll-mt-20 py-8">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0">
          <h2 id={`title-${e.id}`} className="font-display text-display-sm text-ink [overflow-wrap:anywhere]">
            {name}
          </h2>
          <p className="mt-1 flex flex-wrap items-center gap-x-3 text-sm text-ink-muted">
            {e.title && <time dateTime={e.date}>{formatLongDate(e.date)}</time>}
            {e.place && (
              <span className="inline-flex items-center gap-1">
                <MapPin className="size-4" aria-hidden />
                {e.place}
              </span>
            )}
          </p>
        </div>
        {journal.isMine && (
          <div className="flex shrink-0">
            <Button variant="ghost" size="icon" aria-label={`Edit ${name}`} title="Edit" onClick={() => setDialog('edit')}>
              <Pencil aria-hidden />
            </Button>
            <Button variant="ghost" size="icon" aria-label={`Delete ${name}`} title="Delete" onClick={() => setDialog('delete')}>
              <Trash2 aria-hidden />
            </Button>
          </div>
        )}
      </div>
      {e.body && <p className="mt-4 leading-relaxed whitespace-pre-wrap text-ink [overflow-wrap:anywhere]">{e.body}</p>}
      {e.media.length > 0 && (
        <div className="mt-5">
          <MediaGrid label={`Photos and videos in ${name}`} items={e.media} onOpen={(m) => onPhoto(m.id)} compact />
        </div>
      )}
      <EntryDialog journal={journal} entry={e} open={dialog === 'edit'} onOpenChange={(o) => setDialog(o ? 'edit' : null)} />
      <DeleteDialog
        title={`Delete ${name}?`}
        description="The text is deleted for good. Its photos stay in your memories."
        label="Delete entry"
        path={`/api/v1/journals/${journal.id}/entries/${e.id}`}
        open={dialog === 'delete'}
        onOpenChange={(o) => setDialog(o ? 'delete' : null)}
        onDeleted={() => setDialog(null)}
      />
    </article>
  )
}
