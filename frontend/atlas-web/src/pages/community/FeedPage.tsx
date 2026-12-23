import { Newspaper, PenLine } from 'lucide-react'
import { Link, useSearchParams } from 'react-router'
import { JoinNotice, LinkTabs } from '@/components/community/Bits'
import { PostList } from '@/components/community/PostList'
import { EmptyState } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { useMembership } from '@/lib/community'
import { useSession } from '@/lib/session'

const tabs = [
  { key: 'everyone', label: 'Everyone', to: '/feed' },
  { key: 'following', label: 'Following', to: '/feed?show=following' },
  { key: 'saved', label: 'Saved', to: '/feed?show=saved' },
]

export function FeedPage() {
  const [params] = useSearchParams()
  const show = tabs.find((t) => t.key === params.get('show'))?.key ?? 'everyone'
  const need = useMembership()
  const isModerator = useSession().data?.user?.roles.some((r) => r === 'Moderator' || r === 'Admin')
  return (
    <div className="mx-auto max-w-2xl px-5 py-8 sm:px-8 lg:py-12">
      <div className="flex flex-wrap items-end justify-between gap-4">
        <div>
          <h1 className="font-display text-display-md text-ink">Travel feed</h1>
          <p className="mt-2 text-lg text-ink-muted">Where people have been, in their own words. Newest first, always.</p>
        </div>
        <Button asChild>
          <Link to="/posts/new">
            <PenLine aria-hidden /> Share something
          </Link>
        </Button>
      </div>
      {isModerator && (
        <p className="mt-4 text-sm">
          <Link to="/moderation" className="font-medium text-forest underline-offset-4 hover:underline">
            Look at what was reported
          </Link>
        </p>
      )}
      <div className="mt-6">
        <LinkTabs label="Feed" tabs={tabs} current={show} />
      </div>
      <div className="mt-6">
        {show === 'everyone' ? (
          <PostList
            path="/feed"
            label="Posts"
            empty={
              <EmptyState icon={<Newspaper className="size-6 text-forest" aria-hidden />} title="Nobody has posted yet">
                Be the first: a photo and two lines are enough.
              </EmptyState>
            }
          />
        ) : need === 'guest' ? (
          <JoinNotice need="guest" to={show === 'saved' ? 'see what you saved' : 'follow people'} />
        ) : show === 'following' ? (
          <PostList
            key="following"
            path="/feed/following"
            label="Posts by people you follow"
            enabled={need !== 'loading'}
            empty={
              <EmptyState title="Nothing here yet" action={<Button asChild><Link to="/travellers">Find travellers</Link></Button>}>
                Posts by the people you follow show here, and your own.
              </EmptyState>
            }
          />
        ) : (
          <PostList key="saved" path="/feed/saved" label="Saved posts" enabled={need !== 'loading'} empty={<EmptyState title="Nothing saved yet">Choose Save on a post to find it again here. Only you can see what you save.</EmptyState>} />
        )}
      </div>
    </div>
  )
}
