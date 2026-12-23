import { Globe, Lock, LoaderCircle, UserPlus, UserRoundCheck, UsersRound } from 'lucide-react'
import type { ReactNode } from 'react'
import { Link, useLocation } from 'react-router'
import { Avatar } from '@/components/account/Avatar'
import { EmptyState } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { ago, audienceWords, setFollow, useCommunityMutation, type Audience, type AuthorTag, type Person } from '@/lib/community'
import { cn } from '@/lib/utils'

export function AuthorLine({ author, at, edited, audience, className }: { author: AuthorTag; at: string; edited?: boolean; audience?: Audience; className?: string }) {
  const Icon = audience === 'private' ? Lock : audience === 'followers' ? UsersRound : Globe
  return (
    <div className={cn('flex min-w-0 items-center gap-3', className)}>
      <Avatar name={author.name} src={author.avatarUrl} className="size-10 shrink-0 text-sm" />
      <div className="min-w-0">
        <p className="truncate font-medium text-ink">
          {author.handle ? (
            <Link to={`/u/${author.handle}`} className="underline-offset-4 hover:underline">
              {author.name}
            </Link>
          ) : (
            author.name
          )}
        </p>
        <p className="flex items-center gap-1.5 text-sm text-ink-muted">
          <time dateTime={at}>{ago(at)}</time>
          {edited && <span>(edited)</span>}
          {audience && audience !== 'public' && (
            <span className="inline-flex items-center gap-1">
              <Icon className="size-3.5" aria-hidden /> {audienceWords[audience]}
            </span>
          )}
        </p>
      </div>
    </div>
  )
}

export function FollowButton({ person, size = 'sm' }: { person: Pick<Person, 'id' | 'name' | 'following'>; size?: 'sm' | 'md' }) {
  const follow = useCommunityMutation(setFollow)
  const on = follow.isPending ? follow.variables.on : person.following
  return (
    <Button variant={on ? 'secondary' : 'primary'} size={size} aria-pressed={on} aria-label={`Follow ${person.name}`} disabled={follow.isPending} onClick={() => follow.mutate({ id: person.id, on: !person.following })}>
      {follow.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : on ? <UserRoundCheck aria-hidden /> : <UserPlus aria-hidden />}
      {on ? 'Following' : 'Follow'}
    </Button>
  )
}

const audiences: { value: Audience; hint: string; icon: typeof Lock }[] = [
  { value: 'public', hint: 'Anyone can see it, with or without an account.', icon: Globe },
  { value: 'followers', hint: 'People who follow you. Anyone can follow a public profile.', icon: UsersRound },
  { value: 'private', hint: 'Nobody else. Share it later if you like.', icon: Lock },
]

export function AudienceField({ value, onChange }: { value: Audience; onChange: (value: Audience) => void }) {
  return (
    <fieldset>
      <legend className="text-sm font-medium text-ink">Who can see it</legend>
      <div className="mt-2 grid gap-2 sm:grid-cols-3">
        {audiences.map((o) => (
          <label
            key={o.value}
            className={cn(
              'flex cursor-pointer gap-3 rounded-lg border p-3 transition-colors has-[:focus-visible]:outline-2 has-[:focus-visible]:outline-offset-2 has-[:focus-visible]:outline-focus',
              value === o.value ? 'border-forest bg-raised' : 'border-line bg-paper hover:border-line-strong',
            )}
          >
            <input type="radio" name="audience" value={o.value} checked={value === o.value} onChange={() => onChange(o.value)} className="sr-only" />
            <o.icon className={cn('mt-0.5 size-4 shrink-0', value === o.value ? 'text-forest' : 'text-ink-faint')} aria-hidden />
            <span>
              <span className="block text-sm font-medium text-ink">{audienceWords[o.value]}</span>
              <span className="block text-sm text-ink-muted">{o.hint}</span>
            </span>
          </label>
        ))}
      </div>
    </fieldset>
  )
}

export function JoinNotice({ need, to }: { need: 'guest' | 'private'; to: string }) {
  const { pathname, search } = useLocation()
  return need === 'guest' ? (
    <EmptyState title={`Sign in to ${to}`} action={<Button asChild><Link to={`/sign-in?next=${encodeURIComponent(pathname + search)}`}>Sign in</Link></Button>}>
      You can read what others share without an account.
    </EmptyState>
  ) : (
    <EmptyState title={`Make your profile public to ${to}`} action={<Button asChild><Link to="/profile">Open your profile</Link></Button>}>
      Yours is private, so nobody could see who is writing. You can go back to private whenever you like, and what you shared is hidden with it.
    </EmptyState>
  )
}

/** Tabs that are links, so that they can be opened, shared and gone back to. */
export function LinkTabs({ label, tabs, current }: { label: string; tabs: { key: string; label: string; to: string }[]; current: string }) {
  return (
    <nav aria-label={label} className="overflow-x-auto border-b border-line">
      <ul className="flex">
        {tabs.map((t) => (
          <li key={t.key}>
            <Link
              to={t.to}
              replace
              aria-current={current === t.key ? 'page' : undefined}
              className={cn('-mb-px block border-b-2 px-4 py-2.5 text-sm font-medium whitespace-nowrap transition-colors', current === t.key ? 'border-forest text-ink' : 'border-transparent text-ink-muted hover:text-ink')}
            >
              {t.label}
            </Link>
          </li>
        ))}
      </ul>
    </nav>
  )
}

export function MoreButton({ query, children = 'Show more' }: { query: { hasNextPage: boolean; isFetchingNextPage: boolean; isFetchNextPageError: boolean; fetchNextPage: () => unknown }; children?: ReactNode }) {
  if (!query.hasNextPage) return null
  return (
    <div className="mt-8 text-center">
      {query.isFetchNextPageError && (
        <p role="alert" className="mb-3 text-sm text-danger">
          More couldn’t be loaded. Try again.
        </p>
      )}
      <Button variant="secondary" disabled={query.isFetchingNextPage} onClick={() => query.fetchNextPage()}>
        {query.isFetchingNextPage && <LoaderCircle className="animate-spin" aria-hidden />}
        {children}
      </Button>
    </div>
  )
}
