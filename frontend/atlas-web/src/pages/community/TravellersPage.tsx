import { Search, UsersRound } from 'lucide-react'
import { useDeferredValue, useState, type ReactNode } from 'react'
import { Link, useSearchParams } from 'react-router'
import { Avatar } from '@/components/account/Avatar'
import { FollowButton, LinkTabs, MoreButton } from '@/components/community/Bits'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { SelectField, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { apiSend } from '@/lib/api'
import { api, itemsOf, setBlock, useCommunity, useCommunityMutation, usePaged, type Person } from '@/lib/community'
import { styleLabel } from '@/lib/destinations'
import { travelStyles } from '@/lib/session'

const tabs = [
  { key: 'find', label: 'Find people', to: '/travellers' },
  { key: 'following', label: 'Following', to: '/travellers?show=following' },
  { key: 'followers', label: 'Followers', to: '/travellers?show=followers' },
  { key: 'blocks', label: 'Blocked', to: '/travellers?show=blocks' },
]

export function TravellersPage() {
  const [params] = useSearchParams()
  const show = tabs.find((t) => t.key === params.get('show'))?.key ?? 'find'
  return (
    <div className="mx-auto max-w-3xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Travellers</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">Find people who like to travel the way you do.</p>
      <div className="mt-6">
        <LinkTabs label="Travellers" tabs={tabs} current={show} />
      </div>
      <div className="mt-6">
        {show === 'find' ? (
          <Find />
        ) : show === 'following' ? (
          <Mine key="following" path="/following" label="People you follow" empty={<EmptyState title="You don’t follow anyone yet">Their posts will show in your feed. Nobody else can see whom you follow.</EmptyState>} action={(p) => <FollowButton person={p} />} />
        ) : show === 'followers' ? (
          <Mine key="followers" path="/followers" label="Your followers" empty={<EmptyState title="No followers yet">People who follow you see what you share with followers.</EmptyState>} action={(p) => <Undo person={p} label="Remove" change={(id) => apiSend('DELETE', `${api}/followers/${id}`)} />} />
        ) : (
          <Mine key="blocks" path="/blocks" label="People you blocked" empty={<EmptyState title="Nobody is blocked">You can block someone from their profile or from one of their posts.</EmptyState>} action={(p) => <Undo person={p} label="Unblock" change={(id) => setBlock({ id, on: false })} />} />
        )}
      </div>
    </div>
  )
}

function Find() {
  const [text, setText] = useState('')
  const [style, setStyle] = useState('')
  const q = useDeferredValue(text.trim())
  const query = new URLSearchParams({ ...(q && { text: q }), ...(style && { style }) }).toString()
  const people = usePaged<Person>(`/people${query && `?${query}`}`, true, 'after')
  const items = itemsOf(people.data?.pages)
  return (
    <>
      <form role="search" className="grid gap-4 sm:grid-cols-2" onSubmit={(e) => e.preventDefault()}>
        <TextField label="Name, address or city" type="search" value={text} maxLength={60} onChange={(e) => setText(e.target.value)} />
        <SelectField label="Likes" value={style} onChange={(e) => setStyle(e.target.value)}>
          <option value="">Anything</option>
          {travelStyles.map((s) => (
            <option key={s.value} value={s.value}>
              {s.label}
            </option>
          ))}
        </SelectField>
      </form>
      <p className="mt-3 text-sm text-ink-muted">
        Only people who chose to be listed are here. You can{' '}
        <Link to="/profile" className="font-medium text-forest underline underline-offset-4">
          list yourself
        </Link>{' '}
        too.
      </p>
      <div className="mt-6">
        {people.isPending ? (
          <Waiting />
        ) : people.isError && !people.data ? (
          <LoadError title="The list couldn’t be loaded" error={people.error} onRetry={() => people.refetch()} />
        ) : items.length === 0 && !people.hasNextPage ? (
          <EmptyState icon={query ? <Search className="size-6 text-forest" aria-hidden /> : <UsersRound className="size-6 text-forest" aria-hidden />} title={query ? 'Nobody matches' : 'Nobody is listed yet'}>
            {query ? 'Try fewer letters, or another interest.' : 'You could be the first.'}
          </EmptyState>
        ) : (
          <People label="Travellers" people={items} action={(p) => !p.isMe && <FollowButton person={p} />} />
        )}
        <MoreButton query={people} />
      </div>
    </>
  )
}

function Mine({ path, label, empty, action }: { path: string; label: string; empty: ReactNode; action: (person: Person) => ReactNode }) {
  const people = useCommunity<Person[]>(path)
  if (people.isPending) return <Waiting />
  if (people.isError) return <LoadError title="The list couldn’t be loaded" error={people.error} onRetry={() => people.refetch()} />
  return people.data.length === 0 ? empty : <People label={label} people={people.data} action={action} />
}

const Waiting = () => (
  <div className="space-y-3">
    <Skeleton className="h-20 w-full" />
    <Skeleton className="h-20 w-full" />
  </div>
)

function People({ label, people, action }: { label: string; people: Person[]; action: (person: Person) => ReactNode }) {
  return (
    <ul aria-label={label} className="divide-y divide-line border-y border-line">
      {people.map((p) => (
        <li key={p.id} className="flex items-start gap-4 py-5">
          <Avatar name={p.name} src={p.avatarUrl} className="size-12 shrink-0" />
          <div className="min-w-0 flex-1 [overflow-wrap:anywhere]">
            <p className="font-medium text-ink">
              {p.handle ? (
                <Link to={`/u/${p.handle}`} className="underline-offset-4 hover:underline">
                  {p.name}
                </Link>
              ) : (
                p.name
              )}
            </p>
            <p className="text-sm text-ink-muted">{p.handle ? [`@${p.handle}`, p.homeCity].filter(Boolean).join(', ') : 'Their profile is private now.'}</p>
            {p.bio && <p className="mt-2 line-clamp-2 text-ink">{p.bio}</p>}
            {p.travelStyles.length > 0 && <p className="mt-2 text-sm text-ink-muted">Likes {p.travelStyles.map((s) => styleLabel(s).toLowerCase()).join(', ')}</p>}
          </div>
          <div className="shrink-0">{action(p)}</div>
        </li>
      ))}
    </ul>
  )
}

function Undo({ person, label, change }: { person: Person; label: string; change: (id: string) => Promise<void> }) {
  const undo = useCommunityMutation(change)
  return (
    <>
      <Button variant="secondary" size="sm" aria-label={`${label} ${person.name}`} disabled={undo.isPending} onClick={() => undo.mutate(person.id)}>
        {label}
      </Button>
      {undo.isError && (
        <p role="alert" className="mt-1 text-sm text-danger">
          {undo.error.message}
        </p>
      )}
    </>
  )
}
