import { Bookmark, Ellipsis, FolderPlus, Flag, Heart, ListTree, MapPin, MessageCircle, Pencil, ShieldAlert, Trash2, UserX } from 'lucide-react'
import { useState } from 'react'
import { Link, useLocation, useNavigate } from 'react-router'
import { Button } from '@/components/ui/button'
import { Menu, MenuContent, MenuItem, MenuTrigger } from '@/components/ui/menu'
import { Skeleton } from '@/components/ui/skeleton'
import { count, describePhoto, photoThumbnail, photoUrl, useKeep, useLike, type Post } from '@/lib/community'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'
import { AuthorLine } from './Bits'
import { AddToListDialog, BlockDialog, DeletePostDialog, ReportDialog } from './Dialogs'

/** A post in a list. A guide or itinerary leads with its title, a post with what was written. */
export function PostCard({ post }: { post: Post }) {
  const to = `/posts/${post.id}`
  return (
    <article className="rounded-lg border border-line bg-raised p-5 sm:p-6">
      <div className="flex items-start justify-between gap-3">
        <AuthorLine author={post.author} at={post.publishedAt} edited={post.editedAt !== null} audience={post.audience} />
        <PostMenu post={post} />
      </div>
      {post.removed && <Removed kind={post.kind} />}
      {post.title && (
        <h2 className="mt-4 font-display text-display-sm text-ink [overflow-wrap:anywhere]">
          <Link to={to} className="underline-offset-4 hover:underline">
            {post.title}
          </Link>
        </h2>
      )}
      <PostFacts post={post} className="mt-2" />
      {post.body && (
        <p className="mt-3 max-w-prose whitespace-pre-line text-ink [overflow-wrap:anywhere]">
          {post.body}
          {post.isExcerpt && (
            <>
              {'… '}
              <Link to={to} className="font-medium text-forest underline-offset-4 hover:underline">
                Read on<span className="sr-only">: {post.title ?? `post by ${post.author.name}`}</span>
              </Link>
            </>
          )}
        </p>
      )}
      {post.photos.length > 0 && (
        <Link to={to} aria-label={`Open the ${post.photos.length === 1 ? 'photo' : `${post.photos.length} photos`} by ${post.author.name}`} className="mt-4 block overflow-hidden rounded-md">
          {post.photos.length === 1 ? (
            <img src={photoUrl(post.photos[0]!.id)} alt={describePhoto(post, 0)} loading="lazy" decoding="async" width={post.photos[0]!.width} height={post.photos[0]!.height} className="max-h-[32rem] w-full bg-surface object-cover" />
          ) : (
            <span className={cn('grid gap-1', post.photos.length === 2 ? 'grid-cols-2' : 'grid-cols-3')}>
              {post.photos.slice(0, 3).map((p, i) => (
                <span key={p.id} className="relative block aspect-square">
                  <img src={photoThumbnail(p.id)} alt={describePhoto(post, i)} loading="lazy" decoding="async" className="size-full bg-surface object-cover" />
                  {i === 2 && post.photos.length > 3 && <span className="absolute right-2 bottom-2 rounded-full bg-ink px-2.5 py-1 text-sm font-medium text-paper tabular-nums">+{post.photos.length - 3}</span>}
                </span>
              ))}
            </span>
          )}
        </Link>
      )}
      <PostActions post={post} className="mt-4" />
    </article>
  )
}

export function Removed({ kind }: { kind: string }) {
  return (
    <p className="mt-4 flex items-start gap-2 rounded-md border border-danger/40 bg-danger/5 px-4 py-3 text-sm text-ink">
      <ShieldAlert className="mt-0.5 size-4 shrink-0 text-danger" aria-hidden /> A moderator removed this {kind}. Only you can see it now.
    </p>
  )
}

export function PostFacts({ post, className }: { post: Post; className?: string }) {
  if (!post.place && post.kind === 'post') return null
  return (
    <p className={cn('flex flex-wrap items-center gap-x-4 gap-y-1 text-sm text-ink-muted', className)}>
      {post.kind === 'guide' && <span>Guide</span>}
      {post.kind === 'itinerary' && (
        <span className="inline-flex items-center gap-1.5">
          <ListTree className="size-4" aria-hidden /> {post.days}-day itinerary
        </span>
      )}
      {post.place && (
        <Link to={`/destinations/${post.place.slug}`} className="inline-flex items-center gap-1.5 underline-offset-4 hover:text-ink hover:underline">
          <MapPin className="size-4" aria-hidden /> {post.place.name}
        </Link>
      )}
    </p>
  )
}

export function PostActions({ post, className }: { post: Post; className?: string }) {
  const signedIn = useSession().data?.authenticated ?? false
  const navigate = useNavigate()
  const { pathname, search } = useLocation()
  const like = useLike()
  const keep = useKeep()
  const asMember = (then: () => void) => () => (signedIn ? then() : navigate(`/sign-in?next=${encodeURIComponent(pathname + search)}`))
  const failed = like.error ?? keep.error
  if (post.removed) return null
  return (
    <div className={className}>
      <div className="-mx-2 flex items-center gap-1">
        <Button variant="ghost" size="sm" className="px-2 tabular-nums" aria-pressed={post.liked} aria-label={`Like, ${count(post.likes, 'like')}`} onClick={asMember(() => like.mutate({ id: post.id, on: !post.liked }))}>
          <Heart className={cn(post.liked && 'fill-current text-danger')} aria-hidden /> {post.likes}
        </Button>
        <Button variant="ghost" size="sm" className="px-2 tabular-nums" asChild>
          <Link to={`/posts/${post.id}#comments`} aria-label={count(post.comments, 'comment')}>
            <MessageCircle aria-hidden /> {post.comments}
          </Link>
        </Button>
        <Button variant="ghost" size="sm" className="ml-auto px-2" aria-pressed={post.saved} aria-label="Save" onClick={asMember(() => keep.mutate({ id: post.id, on: !post.saved }))}>
          <Bookmark className={cn(post.saved && 'fill-current text-forest')} aria-hidden /> {post.saved ? 'Saved' : 'Save'}
        </Button>
      </div>
      {failed && (
        <p role="alert" className="mt-1 text-sm text-danger">
          {failed.message}
        </p>
      )}
    </div>
  )
}

export function PostMenu({ post, onGone }: { post: Post; onGone?: () => void }) {
  const signedIn = useSession().data?.authenticated ?? false
  const navigate = useNavigate()
  const [dialog, setDialog] = useState<'report' | 'block' | 'delete' | 'list' | null>(null)
  const toggle = (name: typeof dialog) => ({ open: dialog === name, onOpenChange: (o: boolean) => setDialog(o ? name : null) })
  if (!signedIn) return null
  return (
    <>
      <Menu>
        <MenuTrigger asChild>
          <Button variant="ghost" size="icon" className="-mt-1 -mr-2 shrink-0" aria-label={`More about ${post.title ?? `the post by ${post.author.name}`}`}>
            <Ellipsis aria-hidden />
          </Button>
        </MenuTrigger>
        <MenuContent align="end">
          {!post.removed && (
            <MenuItem onSelect={() => setDialog('list')}>
              <FolderPlus aria-hidden /> Add to a collection
            </MenuItem>
          )}
          {post.isMine ? (
            <>
              <MenuItem onSelect={() => navigate(`/posts/${post.id}/edit`)}>
                <Pencil aria-hidden /> Edit
              </MenuItem>
              <MenuItem onSelect={() => setDialog('delete')}>
                <Trash2 aria-hidden /> Delete
              </MenuItem>
            </>
          ) : (
            <>
              <MenuItem onSelect={() => setDialog('report')}>
                <Flag aria-hidden /> Report
              </MenuItem>
              <MenuItem onSelect={() => setDialog('block')}>
                <UserX aria-hidden /> Block {post.author.name}
              </MenuItem>
            </>
          )}
        </MenuContent>
      </Menu>
      <AddToListDialog postId={post.id} {...toggle('list')} />
      <DeletePostDialog post={post} onDeleted={onGone} {...toggle('delete')} />
      <ReportDialog subject="post" id={post.id} {...toggle('report')} />
      <BlockDialog person={post.author} postId={post.id} onBlocked={onGone} {...toggle('block')} />
    </>
  )
}

export function PostSkeleton() {
  return (
    <div className="rounded-lg border border-line bg-raised p-5 sm:p-6">
      <div className="flex items-center gap-3">
        <Skeleton className="size-10 rounded-full" />
        <Skeleton className="h-4 w-36" />
      </div>
      <Skeleton className="mt-5 h-4 w-full" />
      <Skeleton className="mt-2 h-4 w-3/4" />
      <Skeleton className="mt-5 h-48 w-full" />
    </div>
  )
}
