import { ArrowLeft, Ellipsis, Flag, MapPin, Pencil, Trash2, X } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { ListDialog, ReportDialog } from '@/components/community/Dialogs'
import { PostCard, Removed } from '@/components/community/PostCard'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { PlacePicker } from '@/components/trips/PlacePicker'
import { Button } from '@/components/ui/button'
import { Menu, MenuContent, MenuItem, MenuTrigger } from '@/components/ui/menu'
import { Skeleton } from '@/components/ui/skeleton'
import { ApiError, apiSend } from '@/lib/api'
import { api, useCommunity, useCommunityMutation, type ListDetail } from '@/lib/community'
import { useSession } from '@/lib/session'

export function SharedListPage() {
  const { id = '' } = useParams()
  const list = useCommunity<ListDetail>(`/collections/${id}`)
  return (
    <div className="mx-auto max-w-2xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/collections" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Collections
      </Link>
      {list.isPending ? (
        <Skeleton className="h-40 w-full" />
      ) : list.isError ? (
        list.error instanceof ApiError && list.error.status === 404 ? (
          <EmptyState title="This collection isn’t here" action={<Button asChild><Link to="/collections">See other collections</Link></Button>}>
            It may have been deleted, or it isn’t shared with you.
          </EmptyState>
        ) : (
          <LoadError title="This collection couldn’t be loaded" error={list.error} onRetry={() => list.refetch()} />
        )
      ) : (
        <ListView list={list.data} />
      )}
    </div>
  )
}

function ListView({ list }: { list: ListDetail }) {
  const c = list.collection
  const signedIn = useSession().data?.authenticated ?? false
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'edit' | 'delete' | 'report' | null>(null)
  const toggle = (name: typeof dialog) => ({ open: dialog === name, onOpenChange: (o: boolean) => setDialog(o ? name : null) })
  const add = useCommunityMutation((placeSlug: string) => apiSend('POST', `${api}/collections/${c.id}/items`, { placeSlug }))
  const take = useCommunityMutation((item: string) => apiSend('DELETE', `${api}/collections/${c.id}/items/${item}`))
  const remove = useCommunityMutation(() => apiSend('DELETE', `${api}/collections/${c.id}`), c.id)
  const failed = add.error ?? take.error
  return (
    <>
      <header className="flex items-start justify-between gap-4 border-b border-line pb-6">
        <div className="min-w-0">
          <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{c.title}</h1>
          {c.description && <p className="mt-2 text-lg whitespace-pre-line text-ink-muted [overflow-wrap:anywhere]">{c.description}</p>}
          <p className="mt-3 text-sm text-ink-muted">
            By{' '}
            {c.owner.handle ? (
              <Link to={`/u/${c.owner.handle}`} className="font-medium text-forest underline underline-offset-4">
                {c.owner.name}
              </Link>
            ) : (
              c.owner.name
            )}
            {c.isMine && (c.audience === 'public' ? '. Everyone can see it.' : c.audience === 'followers' ? '. Your followers can see it.' : '. Only you can see it.')}
          </p>
          {c.removed && <Removed kind="collection" />}
        </div>
        {signedIn && (
          <Menu>
            <MenuTrigger asChild>
              <Button variant="ghost" size="icon" className="shrink-0" aria-label={`More about ${c.title}`}>
                <Ellipsis aria-hidden />
              </Button>
            </MenuTrigger>
            <MenuContent align="end">
              {c.isMine ? (
                <>
                  <MenuItem onSelect={() => setDialog('edit')}>
                    <Pencil aria-hidden /> Edit
                  </MenuItem>
                  <MenuItem onSelect={() => setDialog('delete')}>
                    <Trash2 aria-hidden /> Delete
                  </MenuItem>
                </>
              ) : (
                <MenuItem onSelect={() => setDialog('report')}>
                  <Flag aria-hidden /> Report
                </MenuItem>
              )}
            </MenuContent>
          </Menu>
        )}
      </header>
      <ListDialog existing={list} onSaved={() => {}} {...toggle('edit')} />
      <ReportDialog subject="collection" id={c.id} {...toggle('report')} />
      <Modal {...toggle('delete')} title={`Delete “${c.title}”?`} description="The list goes for good. The places, guides and posts in it stay.">
        <form
          className="mt-5 space-y-4"
          onSubmit={(e) => {
            e.preventDefault()
            remove.mutate(undefined, { onSuccess: () => navigate('/collections?show=mine', { replace: true }) })
          }}
        >
          <ModalError error={remove.error} show />
          <ModalActions busy={remove.isPending} submitLabel="Delete" danger />
        </form>
      </Modal>

      {failed && (
        <div className="mt-5">
          <ModalError error={failed} show />
        </div>
      )}
      {list.items.length === 0 ? (
        <div className="mt-8">
          <EmptyState title="Nothing in it yet">{c.isMine ? 'Add a place below, or choose “Add to a collection” on a post or guide.' : 'Come back later.'}</EmptyState>
        </div>
      ) : (
        <ul aria-label="In this collection" className="mt-8 space-y-5">
          {list.items.map((i) => {
            const name = i.place?.name ?? i.post?.title ?? `the post by ${i.post?.author.name}`
            return (
              <li key={i.id}>
                {i.place && (
                  <div className="flex items-center gap-4 rounded-lg border border-line bg-raised p-5">
                    <MapPin className="size-5 shrink-0 text-forest" aria-hidden />
                    <div className="min-w-0 flex-1">
                      <h2 className="font-display text-xl text-ink">
                        <Link to={`/destinations/${i.place.slug}`} className="underline-offset-4 hover:underline">
                          {i.place.name}
                        </Link>
                      </h2>
                      {i.place.country && <p className="text-sm text-ink-muted">{i.place.country}</p>}
                    </div>
                  </div>
                )}
                {i.post && <PostCard post={i.post} />}
                {c.isMine && (
                  <Button variant="ghost" size="sm" className="mt-1" disabled={take.isPending} aria-label={`Take ${name} out`} onClick={() => take.mutate(i.id)}>
                    <X aria-hidden /> Take out
                  </Button>
                )}
              </li>
            )
          })}
        </ul>
      )}
      {list.unavailable > 0 && <p className="mt-6 text-sm text-ink-muted">{list.unavailable === 1 ? '1 post in it isn’t shared with you, or is gone.' : `${list.unavailable} posts in it aren’t shared with you, or are gone.`}</p>}
      {c.isMine && (
        <div className="mt-8 border-t border-line pt-6">
          <PlacePicker label="Add a place" exclude={list.items.flatMap((i) => (i.place ? [i.place.slug] : []))} disabled={add.isPending} onPick={(p) => add.mutate(p.slug)} />
        </div>
      )}
    </>
  )
}
