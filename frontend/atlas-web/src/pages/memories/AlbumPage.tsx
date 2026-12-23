import { ArrowLeft, Images, Pencil, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage } from '@/components/forms/fields'
import { CollectionDialog } from '@/components/memories/CollectionDialog'
import { MediaGrid } from '@/components/memories/MediaGrid'
import { DeleteDialog, MediaViewer } from '@/components/memories/MediaViewer'
import { ChooseFiles, UploadProgress } from '@/components/memories/UploadPanel'
import { Modal } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { apiSend } from '@/lib/api'
import { useAlbum, useMemoryMutation, useTimeline, useUploads, visibilityWords, type Album } from '@/lib/memories'

export function AlbumPage() {
  const { id = '' } = useParams()
  const album = useAlbum(id)
  return (
    <div className="mx-auto max-w-6xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/memories?view=albums" className="inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden />
        Albums
      </Link>
      {album.isPending ? (
        <Skeleton className="mt-6 h-64 w-full" />
      ) : album.isError ? (
        <LoadError className="mt-6" title="This album couldn’t be opened" error={album.error} onRetry={() => album.refetch()} />
      ) : (
        <AlbumView album={album.data} />
      )}
    </div>
  )
}

function AlbumView({ album }: { album: Album }) {
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'edit' | 'delete' | 'add' | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  const uploads = useUploads()
  const add = useMemoryMutation((mediaIds: string[]) => apiSend('POST', `/api/v1/albums/${album.id}/items`, { mediaIds }))
  const takeOut = useMemoryMutation((mediaId: string) => apiSend('DELETE', `/api/v1/albums/${album.id}/items/${mediaId}`))
  const problem = add.error ?? takeOut.error
  return (
    <>
      <header className="mt-5">
        <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{album.title}</h1>
        <p className="mt-2 text-ink-muted">{visibilityWords(album)}</p>
        {album.isMine && (
          <div className="mt-4 flex flex-wrap gap-2">
            <ChooseFiles
              label="Upload to album"
              busy={uploads.busy}
              onFiles={async (files) => {
                const added = await uploads.start(files, { tripId: album.trip?.id })
                if (added.length > 0) add.mutate(added.map((m) => m.id))
              }}
            />
            <Button variant="secondary" onClick={() => setDialog('add')}>
              Choose from your memories
            </Button>
            <Button variant="secondary" onClick={() => setDialog('edit')}>
              <Pencil aria-hidden />
              Edit album
            </Button>
            <Button variant="secondary" onClick={() => setDialog('delete')}>
              <Trash2 aria-hidden />
              Delete album
            </Button>
          </div>
        )}
        <UploadProgress state={uploads} />
        {problem && (
          <div className="mt-3">
            <FormMessage tone="error">{problem.message}</FormMessage>
          </div>
        )}
      </header>
      <div className="mt-8">
        {album.items.length === 0 ? (
          <EmptyState icon={<Images className="size-6 text-forest" aria-hidden />} title="Nothing in this album yet">
            {album.isMine ? 'Upload photos here, or choose some you have already added.' : `${album.author} hasn’t added anything yet.`}
          </EmptyState>
        ) : (
          <MediaGrid label="Photos and videos in this album" items={album.items} onOpen={(m) => setOpen(m.id)} />
        )}
      </div>

      <MediaViewer items={album.items} openId={open} onOpenChange={setOpen} onRemove={album.isMine ? (id) => takeOut.mutate(id) : undefined} />
      <Modal open={dialog === 'add'} onOpenChange={(o) => setDialog(o ? 'add' : null)} title="Choose from your memories" description={album.visibility === 'trip' ? 'The people on the trip will see what you add.' : undefined} wide>
        <Chooser
          inAlbum={new Set(album.items.map((m) => m.id))}
          onAdd={(ids) => {
            add.mutate(ids)
            setDialog(null)
          }}
        />
      </Modal>
      <CollectionDialog kind="album" existing={album} open={dialog === 'edit'} onOpenChange={(o) => setDialog(o ? 'edit' : null)} onSaved={() => setDialog(null)} />
      <DeleteDialog
        title={`Delete ${album.title}?`}
        description="Only the album goes. The photos in it stay in your memories."
        label="Delete album"
        path={`/api/v1/albums/${album.id}`}
        open={dialog === 'delete'}
        onOpenChange={(o) => setDialog(o ? 'delete' : null)}
        onDeleted={() => navigate('/memories?view=albums', { replace: true })}
      />
    </>
  )
}

function Chooser({ inAlbum, onAdd }: { inAlbum: ReadonlySet<string>; onAdd: (ids: string[]) => void }) {
  const timeline = useTimeline('', true)
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set())
  const items = timeline.data?.pages.flatMap((p) => p.items.flatMap((i) => (i.media && !inAlbum.has(i.media.id) ? [i.media] : []))) ?? []
  return (
    <div className="mt-5">
      {timeline.isPending ? (
        <p className="text-ink-muted">Loading…</p>
      ) : timeline.isError ? (
        <LoadError title="Your memories couldn’t be loaded" error={timeline.error} onRetry={() => timeline.refetch()} />
      ) : items.length === 0 ? (
        <p className="text-ink-muted">All your photos and videos are already in this album.</p>
      ) : (
        <MediaGrid
          label="Your photos and videos"
          items={items}
          chosen={chosen}
          compact
          onOpen={(m) =>
            setChosen((now) => {
              const next = new Set(now)
              if (!next.delete(m.id)) next.add(m.id)
              return next
            })
          }
        />
      )}
      {timeline.hasNextPage && (
        <Button variant="ghost" size="sm" className="mt-3" disabled={timeline.isFetchingNextPage} onClick={() => timeline.fetchNextPage()}>
          Show older ones
        </Button>
      )}
      <div className="mt-5 flex justify-end">
        <Button disabled={chosen.size === 0} onClick={() => onAdd([...chosen])}>
          {chosen.size > 0 ? `Add ${chosen.size} to album` : 'Add to album'}
        </Button>
      </div>
    </div>
  )
}
