import { useMutation } from '@tanstack/react-query'
import { Activity, Bell, LogIn, LogOut, Monitor, Moon, Settings, Sun, UserPlus, UserRound } from 'lucide-react'
import { useState } from 'react'
import { Link, useNavigate } from 'react-router'
import { Avatar } from '@/components/account/Avatar'
import { Button } from '@/components/ui/button'
import {
  Menu,
  MenuContent,
  MenuItem,
  MenuLabel,
  MenuRadioGroup,
  MenuRadioItem,
  MenuSeparator,
  MenuTrigger,
  PopoverContent,
  PopoverRoot,
  PopoverTrigger,
} from '@/components/ui/menu'
import { apiSend } from '@/lib/api'
import { formatMoment, useInvitations, useMarkRead, useNotifications } from '@/lib/group'
import { useSession, useSetSession } from '@/lib/session'
import { useTheme, type ThemePreference } from '@/lib/theme-context'
import { cn } from '@/lib/utils'

export function NotificationsButton() {
  const [open, setOpen] = useState(false)
  const signedIn = useSession().data?.authenticated ?? false
  const list = useNotifications(signedIn)
  const invitations = useInvitations(signedIn)
  const markRead = useMarkRead()
  const items = list.data?.items ?? []
  const invites = invitations.data ?? []
  const waiting = (list.data?.unread ?? 0) + invites.length
  // Which lines were new when the list was opened: opening marks them read, but they should still stand out.
  const [fresh, setFresh] = useState<ReadonlySet<string>>(new Set())
  const row = 'block px-4 py-3 text-sm hover:bg-surface focus-visible:bg-surface'

  return (
    <PopoverRoot
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setFresh(new Set(items.filter((n) => !n.isRead).map((n) => n.id)))
          if (list.data?.unread && items[0]) markRead.mutate(items[0].createdAt)
        }
      }}
    >
      <PopoverTrigger asChild>
        <Button variant="ghost" size="icon" className="relative" aria-label={waiting ? `Notifications, ${waiting} new` : 'Notifications'}>
          <Bell strokeWidth={1.75} />
          {waiting > 0 && (
            <span aria-hidden className="absolute top-0.5 right-0.5 grid h-4 min-w-4 place-items-center rounded-full bg-forest px-1 text-[10px] font-medium text-on-forest tabular-nums">
              {waiting > 9 ? '9+' : waiting}
            </span>
          )}
        </Button>
      </PopoverTrigger>
      <PopoverContent align="end" className="w-80 max-w-[calc(100vw-2rem)]" aria-label="Notifications">
        <div className="border-b border-line px-4 py-3">
          <p className="text-sm font-medium">Notifications</p>
        </div>
        {list.isError ? (
          <p role="alert" className="px-4 py-6 text-sm text-ink-muted">
            {list.error.message}
          </p>
        ) : items.length + invites.length === 0 ? (
          <div className="px-6 py-10 text-center">
            <Bell className="mx-auto mb-3 size-6 text-ink-faint" strokeWidth={1.5} aria-hidden />
            <p className="text-sm text-ink">You’re all caught up</p>
            <p className="mt-1 text-sm text-ink-muted">Invitations and news from trips you share show up here.</p>
          </div>
        ) : (
          <ul aria-label="Your notifications" className="max-h-96 divide-y divide-line overflow-y-auto">
            {invites.map((i) => (
              <li key={i.id}>
                <Link to={`/invitations/${i.id}`} onClick={() => setOpen(false)} className={cn(row, 'bg-sage-wash')}>
                  <span className="font-medium text-ink [overflow-wrap:anywhere]">
                    {i.invitedBy} invited you to “{i.tripTitle}”.
                  </span>
                  <span className="mt-0.5 block text-ink-muted">See the invitation</span>
                </Link>
              </li>
            ))}
            {items.map((n) => {
              const body = (
                <>
                  <span className={cn('[overflow-wrap:anywhere]', !n.isRead || fresh.has(n.id) ? 'font-medium text-ink' : 'text-ink-muted')}>{n.text}</span>
                  <span className="mt-0.5 block text-ink-muted">{formatMoment(n.createdAt)}</span>
                </>
              )
              return (
                <li key={n.id}>
                  {n.link ? (
                    <Link to={n.link} onClick={() => setOpen(false)} className={row}>
                      {body}
                    </Link>
                  ) : (
                    <div className="px-4 py-3 text-sm">{body}</div>
                  )}
                </li>
              )
            })}
          </ul>
        )}
      </PopoverContent>
    </PopoverRoot>
  )
}

const themeOptions: { value: ThemePreference; label: string; icon: typeof Sun }[] = [
  { value: 'light', label: 'Light', icon: Sun },
  { value: 'dark', label: 'Dark', icon: Moon },
  { value: 'system', label: 'Match device', icon: Monitor },
]

export function ProfileMenu() {
  const { preference, setPreference } = useTheme()
  const navigate = useNavigate()
  const session = useSession()
  const setSession = useSetSession()
  const user = session.data?.user ?? null
  const signOut = useMutation({
    mutationFn: () => apiSend('POST', '/api/v1/auth/sign-out'),
    onSuccess: () => {
      navigate('/')
      setSession(null, { identityChanged: true })
    },
  })

  return (
    <Menu>
      <MenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={user ? `Account menu for ${user.profile.displayName}` : 'Account and appearance'} className="rounded-full">
          {user ? (
            <Avatar name={user.profile.displayName} src={user.profile.avatarUrl} className="size-8 text-xs" />
          ) : (
            <span className="grid size-8 place-items-center rounded-full border border-line-strong bg-surface text-ink-muted">
              <UserRound className="size-4" strokeWidth={1.75} />
            </span>
          )}
        </Button>
      </MenuTrigger>
      <MenuContent align="end">
        {user ? (
          <>
            <div className="max-w-64 px-2.5 py-2">
              <p className="truncate text-sm font-medium">{user.profile.displayName}</p>
              <p className="truncate text-sm text-ink-muted">{user.email}</p>
            </div>
            <MenuSeparator />
            <MenuItem onSelect={() => navigate('/profile')}>
              <UserRound /> Profile
            </MenuItem>
            <MenuItem onSelect={() => navigate('/settings')}>
              <Settings /> Settings
            </MenuItem>
            {user.roles.includes('Admin') && (
              <MenuItem onSelect={() => navigate('/admin/ai')}>
                <Activity /> AI use
              </MenuItem>
            )}
          </>
        ) : (
          <>
            <div className="px-2.5 py-2">
              <p className="text-sm font-medium">You’re browsing as a guest</p>
              <p className="text-sm text-ink-muted">Sign in to save trips and places.</p>
            </div>
            <MenuSeparator />
            <MenuItem onSelect={() => navigate('/sign-in')}>
              <LogIn /> Sign in
            </MenuItem>
            <MenuItem onSelect={() => navigate('/sign-up')}>
              <UserPlus /> Create an account
            </MenuItem>
            <MenuItem onSelect={() => navigate('/settings')}>
              <Settings /> Settings
            </MenuItem>
          </>
        )}
        <MenuSeparator />
        <MenuLabel>Appearance</MenuLabel>
        <MenuRadioGroup value={preference} onValueChange={(v) => setPreference(v as ThemePreference)}>
          {themeOptions.map((o) => (
            <MenuRadioItem key={o.value} value={o.value}>
              <o.icon /> {o.label}
            </MenuRadioItem>
          ))}
        </MenuRadioGroup>
        {user && (
          <>
            <MenuSeparator />
            <MenuItem onSelect={() => signOut.mutate()} disabled={signOut.isPending}>
              <LogOut /> Sign out
            </MenuItem>
          </>
        )}
      </MenuContent>
    </Menu>
  )
}
