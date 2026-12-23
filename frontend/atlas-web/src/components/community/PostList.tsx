import type { ReactNode } from 'react'
import { LoadError } from '@/components/destinations/States'
import { itemsOf, usePaged, type Post } from '@/lib/community'
import { MoreButton } from './Bits'
import { PostCard, PostSkeleton } from './PostCard'

export function PostList({ path, label, empty, enabled = true }: { path: string; label: string; empty: ReactNode; enabled?: boolean }) {
  const posts = usePaged<Post>(path, enabled)
  if (posts.isPending)
    return (
      <div className="space-y-5" data-testid="posts-loading">
        <PostSkeleton />
        <PostSkeleton />
      </div>
    )
  if (posts.isError && !posts.data) return <LoadError title="The posts couldn’t be loaded" error={posts.error} onRetry={() => posts.refetch()} />
  const items = itemsOf(posts.data.pages)
  // A page can be empty while there are more: what is on it may be hidden from this reader.
  if (items.length === 0 && !posts.hasNextPage) return empty
  return (
    <>
      <ul aria-label={label} className="space-y-5">
        {items.map((p) => (
          <li key={p.id}>
            <PostCard post={p} />
          </li>
        ))}
      </ul>
      <MoreButton query={posts} />
    </>
  )
}
