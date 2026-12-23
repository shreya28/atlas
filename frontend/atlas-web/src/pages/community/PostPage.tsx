import { ArrowLeft, Luggage } from 'lucide-react'
import { useState } from 'react'
import { Link, useLocation, useNavigate, useParams } from 'react-router'
import { AuthorLine } from '@/components/community/Bits'
import { Comments } from '@/components/community/Comments'
import { CopyTripDialog } from '@/components/community/Dialogs'
import { PostActions, PostFacts, PostMenu, PostSkeleton, Removed } from '@/components/community/PostCard'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Modal } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { ApiError } from '@/lib/api'
import { count, describePhoto, photoThumbnail, photoUrl, useCommunity, type Itinerary, type Post } from '@/lib/community'
import { useSession } from '@/lib/session'
import { activityKinds } from '@/lib/trips'

export function PostPage() {
  const { id = '' } = useParams()
  const post = useCommunity<Post>(`/posts/${id}`)
  return (
    <div className="mx-auto max-w-3xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/feed" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Travel feed
      </Link>
      {post.isPending ? (
        <PostSkeleton />
      ) : post.isError ? (
        post.error instanceof ApiError && post.error.status === 404 ? (
          <EmptyState title="This post isn’t here" action={<Button asChild><Link to="/feed">Go to the feed</Link></Button>}>
            It may have been deleted, or it isn’t shared with you.
          </EmptyState>
        ) : (
          <LoadError title="This post couldn’t be loaded" error={post.error} onRetry={() => post.refetch()} />
        )
      ) : (
        <PostView post={post.data} />
      )}
    </div>
  )
}

function PostView({ post }: { post: Post }) {
  const navigate = useNavigate()
  return (
    <article>
      <header>
        <div className="flex items-start justify-between gap-3">
          <AuthorLine author={post.author} at={post.publishedAt} edited={post.editedAt !== null} audience={post.audience} />
          <PostMenu post={post} onGone={() => navigate('/feed', { replace: true })} />
        </div>
        {post.removed && <Removed kind={post.kind} />}
        <h1 className={post.title ? 'mt-6 font-display text-display-md text-ink [overflow-wrap:anywhere]' : 'sr-only'}>{post.title ?? `Post by ${post.author.name}`}</h1>
        <PostFacts post={post} className="mt-3" />
      </header>
      {post.body && <p className="mt-6 max-w-prose text-lg leading-relaxed whitespace-pre-line text-ink [overflow-wrap:anywhere]">{post.body}</p>}
      {post.photos.length > 0 && <Photos post={post} />}
      {post.itinerary && <Days post={post} itinerary={post.itinerary} />}
      <PostActions post={post} className="mt-8 border-t border-line pt-4" />
      {!post.removed && <Comments post={post} />}
    </article>
  )
}

function Photos({ post }: { post: Post }) {
  const [open, setOpen] = useState<number | null>(null)
  const shown = open === null ? null : post.photos[open]!
  return (
    <>
      <ul aria-label="Photos" className={post.photos.length === 1 ? 'mt-6' : 'mt-6 grid grid-cols-2 gap-2 sm:grid-cols-3'}>
        {post.photos.map((p, i) => (
          <li key={p.id}>
            <button type="button" onClick={() => setOpen(i)} className="block w-full overflow-hidden rounded-md">
              <img
                src={post.photos.length === 1 ? photoUrl(p.id) : photoThumbnail(p.id)}
                alt={describePhoto(post, i)}
                width={p.width}
                height={p.height}
                decoding="async"
                className={post.photos.length === 1 ? 'max-h-[40rem] w-full bg-surface object-cover' : 'aspect-square size-full bg-surface object-cover'}
              />
            </button>
          </li>
        ))}
      </ul>
      <Modal open={shown !== null} onOpenChange={(o) => !o && setOpen(null)} full title={open === null ? 'Photo' : post.photos.length === 1 ? 'Photo' : `Photo ${open + 1} of ${post.photos.length}`}>
        {shown && open !== null && (
          <>
            <img src={photoUrl(shown.id)} alt={describePhoto(post, open)} className="mt-4 max-h-[70dvh] w-full object-contain" />
            {shown.description && <p className="mt-3 text-ink-muted">{shown.description}</p>}
            <div className="mt-4 flex justify-end gap-2">
              {post.photos.length > 1 && (
                <>
                  <Button variant="secondary" disabled={open === 0} onClick={() => setOpen(open - 1)}>
                    Previous
                  </Button>
                  <Button variant="secondary" disabled={open === post.photos.length - 1} onClick={() => setOpen(open + 1)}>
                    Next
                  </Button>
                </>
              )}
              <Button onClick={() => setOpen(null)}>Close</Button>
            </div>
          </>
        )}
      </Modal>
    </>
  )
}

function Days({ post, itinerary }: { post: Post; itinerary: Itinerary }) {
  const signedIn = useSession().data?.authenticated ?? false
  const [copying, setCopying] = useState(false)
  const { pathname } = useLocation()
  return (
    <section aria-labelledby="itinerary" className="mt-10 border-t border-line pt-8">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 id="itinerary" className="font-display text-display-sm text-ink">
          {count(itinerary.days.length, 'day')}
        </h2>
        {signedIn ? (
          <Button onClick={() => setCopying(true)}>
            <Luggage aria-hidden /> Make it my trip
          </Button>
        ) : (
          <Button asChild>
            <Link to={`/sign-in?next=${encodeURIComponent(pathname)}`}>
              <Luggage aria-hidden /> Make it my trip
            </Link>
          </Button>
        )}
      </div>
      <CopyTripDialog post={post} open={copying} onOpenChange={setCopying} />
      <ol className="mt-6 space-y-8">
        {itinerary.days.map((d, i) => (
          <li key={i} className="grid gap-2 sm:grid-cols-[6rem_minmax(0,1fr)]">
            <h3 className="font-medium text-forest">Day {i + 1}</h3>
            <div>
              {d.title && <p className="font-display text-xl text-ink [overflow-wrap:anywhere]">{d.title}</p>}
              {d.items.length === 0 ? (
                <p className="text-ink-muted">Nothing planned.</p>
              ) : (
                <ul className="mt-1 divide-y divide-line">
                  {d.items.map((item, n) => (
                    <li key={n} className="py-3 [overflow-wrap:anywhere]">
                      <p className="text-ink">{item.title}</p>
                      <p className="text-sm text-ink-muted">{[activityKinds[item.kind], item.place].filter(Boolean).join(', ')}</p>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </li>
        ))}
      </ol>
    </section>
  )
}
