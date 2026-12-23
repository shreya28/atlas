import type { ReactNode } from 'react'
import { Link } from 'react-router'
import { LoadError } from '@/components/destinations/States'
import { Skeleton } from '@/components/ui/skeleton'
import { audienceWords, count, itemsOf, usePaged, type ListSummary } from '@/lib/community'
import { MoreButton } from './Bits'

export function ListCards({ path, label, empty, enabled = true }: { path: string; label: string; empty: ReactNode; enabled?: boolean }) {
  const lists = usePaged<ListSummary>(path, enabled)
  if (lists.isPending) return <Skeleton className="h-32 w-full" />
  if (lists.isError && !lists.data) return <LoadError title="The collections couldn’t be loaded" error={lists.error} onRetry={() => lists.refetch()} />
  const items = itemsOf(lists.data.pages)
  if (items.length === 0 && !lists.hasNextPage) return empty
  return (
    <>
      <ul aria-label={label} className="grid gap-4 sm:grid-cols-2">
        {items.map((l) => (
          <li key={l.id} className="relative flex flex-col rounded-lg border border-line bg-raised p-5 transition-colors hover:border-line-strong">
            <h3 className="font-display text-display-sm text-ink [overflow-wrap:anywhere]">
              <Link to={`/collections/${l.id}`} className="after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none focus-visible:after:outline-2 focus-visible:after:outline-focus">
                {l.title}
              </Link>
            </h3>
            {l.description && <p className="mt-2 line-clamp-2 text-ink-muted [overflow-wrap:anywhere]">{l.description}</p>}
            <p className="mt-auto pt-4 text-sm text-ink-muted">
              {count(l.items, 'item')} by {l.isMine ? 'you' : l.owner.name}
              {l.isMine && `. ${l.removed ? 'Removed by a moderator' : l.audience === 'public' ? 'Everyone can see it' : l.audience === 'followers' ? 'Your followers can see it' : `${audienceWords.private} can see it`}`}
            </p>
          </li>
        ))}
      </ul>
      <MoreButton query={lists} />
    </>
  )
}
