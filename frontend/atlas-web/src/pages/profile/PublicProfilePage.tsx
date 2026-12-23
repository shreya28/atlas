import { Ellipsis, Flag, MapPin, UserX } from 'lucide-react'
import { useState } from 'react'
import { Link, useParams, useSearchParams } from 'react-router'
import { Avatar } from '@/components/account/Avatar'
import { FollowButton, LinkTabs } from '@/components/community/Bits'
import { BlockDialog, ReportDialog } from '@/components/community/Dialogs'
import { ListCards } from '@/components/community/ListCards'
import { PostList } from '@/components/community/PostList'
import { EmptyState } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Menu, MenuContent, MenuItem, MenuTrigger } from '@/components/ui/menu'
import { Skeleton } from '@/components/ui/skeleton'
import { ApiError } from '@/lib/api'
import { count, setBlock, useCommunity, useCommunityMutation, type PersonProfile } from '@/lib/community'
import { styleLabel } from '@/lib/destinations'
import { useSession } from '@/lib/session'

/** A traveller's public profile. Private, paused and unknown profiles look the same: "not found". */
export function PublicProfilePage() {
  const { handle = '' } = useParams()
  const profile = useCommunity<PersonProfile>(`/profiles/${encodeURIComponent(handle)}`)

  if (profile.isPending) {
    return (
      <div className="mx-auto flex max-w-3xl items-center gap-5 px-5 py-14 sm:px-8" data-testid="profile-loading">
        <Skeleton className="size-24 rounded-full" />
        <div className="space-y-3">
          <Skeleton className="h-9 w-56" />
          <Skeleton className="h-4 w-32" />
        </div>
      </div>
    )
  }

  if (profile.isError) {
    const missing = profile.error instanceof ApiError && profile.error.status === 404
    return (
      <div className="mx-auto max-w-xl px-5 py-24 text-center sm:px-8">
        <h1 className="text-lg font-medium text-ink">{missing ? 'There’s no public profile at this address' : 'This profile didn’t load'}</h1>
        <p className="mt-2 text-ink-muted">
          {missing ? 'It may be private, or the address may have changed.' : profile.error.message}
        </p>
        {missing ? (
          <Button className="mt-8" asChild>
            <Link to="/discover">Go to Discover</Link>
          </Button>
        ) : (
          <Button className="mt-8" variant="secondary" onClick={() => profile.refetch()}>
            Try again
          </Button>
        )}
      </div>
    )
  }
  return <ProfileView profile={profile.data} />
}

function ProfileView({ profile }: { profile: PersonProfile }) {
  const p = profile.person
  const signedIn = useSession().data?.authenticated ?? false
  const [params] = useSearchParams()
  const show = params.get('show') === 'collections' ? 'collections' : 'posts'
  const [dialog, setDialog] = useState<'report' | 'block' | null>(null)
  const unblock = useCommunityMutation(setBlock)
  const base = `/u/${p.handle}`
  return (
    <article className="mx-auto max-w-3xl px-5 py-10 sm:px-8 lg:py-14">
      <header className="flex flex-col gap-6 sm:flex-row sm:items-center">
        <Avatar name={p.name} src={p.avatarUrl} className="size-24 text-3xl" />
        <div className="min-w-0 flex-1">
          <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{p.name}</h1>
          <p className="mt-1 text-ink-muted">
            @{p.handle}
            {profile.followsYou && ', follows you'}
          </p>
          {p.homeCity && (
            <p className="mt-2 inline-flex items-center gap-1.5 text-sm text-ink-muted">
              <MapPin className="size-4" aria-hidden /> {p.homeCity}
            </p>
          )}
        </div>
        {signedIn && !p.isMe && !profile.blocked && (
          <div className="flex items-center gap-2 self-start">
            <FollowButton person={p} size="md" />
            <Menu>
              <MenuTrigger asChild>
                <Button variant="ghost" size="icon" aria-label={`More about ${p.name}`}>
                  <Ellipsis aria-hidden />
                </Button>
              </MenuTrigger>
              <MenuContent align="end">
                <MenuItem onSelect={() => setDialog('report')}>
                  <Flag aria-hidden /> Report
                </MenuItem>
                <MenuItem onSelect={() => setDialog('block')}>
                  <UserX aria-hidden /> Block
                </MenuItem>
              </MenuContent>
            </Menu>
          </div>
        )}
      </header>
      <ReportDialog subject="profile" id={p.id} open={dialog === 'report'} onOpenChange={(o) => setDialog(o ? 'report' : null)} />
      <BlockDialog person={p} open={dialog === 'block'} onOpenChange={(o) => setDialog(o ? 'block' : null)} />
      {profile.blocked ? (
        <div className="mt-10">
          <EmptyState title={`You blocked ${p.name}`} action={<Button variant="secondary" disabled={unblock.isPending} onClick={() => unblock.mutate({ id: p.id, on: false })}>Unblock</Button>}>
            You don’t see each other’s posts and comments.
          </EmptyState>
        </div>
      ) : (
        <>
          {p.bio && <p className="mt-8 max-w-prose text-lg whitespace-pre-line text-ink">{p.bio}</p>}
          {p.travelStyles.length > 0 && <p className="mt-4 text-ink-muted">Likes {p.travelStyles.map((s) => styleLabel(s).toLowerCase()).join(', ')}</p>}
          <p className="mt-6 text-sm text-ink-muted">
            {count(profile.posts, 'post')}, {count(profile.followers, 'follower')}, following {profile.following.toLocaleString('en-IN')}
          </p>
          {!profile.isPublic && <p className="mt-2 text-sm text-ink-muted">Your profile is private, so only you can see this page.</p>}
          <div className="mt-8">
            <LinkTabs label={`Shared by ${p.name}`} current={show} tabs={[{ key: 'posts', label: 'Posts and guides', to: base }, { key: 'collections', label: 'Collections', to: `${base}?show=collections` }]} />
          </div>
          <div className="mt-6">
            {show === 'posts' ? (
              <PostList path={`/people/${p.id}/posts`} label={`Posts by ${p.name}`} empty={<EmptyState title="Nothing shared yet" />} />
            ) : (
              <ListCards path={`/people/${p.id}/collections`} label={`Collections by ${p.name}`} empty={<EmptyState title="No collections yet" />} />
            )}
          </div>
        </>
      )}
    </article>
  )
}
