import { useMutation } from '@tanstack/react-query'
import { Bell, LogIn, LogOut, Monitor, Moon, Settings, Sun, UserPlus, UserRound } from 'lucide-react'
import { useNavigate } from 'react-router'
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
import { useSession, useSetSession } from '@/lib/session'
import { useTheme, type ThemePreference } from '@/lib/theme-context'

export function NotificationsButton() {
  return (
    <PopoverRoot>
      <PopoverTrigger asChild>
        <Button variant="ghost" size="icon" aria-label="Notifications">
          <Bell strokeWidth={1.75} />
        </Button>
      </PopoverTrigger>
      <PopoverContent align="end" className="w-80">
        <div className="border-b border-line px-4 py-3">
          <p className="text-sm font-medium">Notifications</p>
        </div>
        <div className="px-6 py-10 text-center">
          <Bell className="mx-auto mb-3 size-6 text-ink-faint" strokeWidth={1.5} aria-hidden />
          <p className="text-sm text-ink">You’re all caught up</p>
          <p className="mt-1 text-sm text-ink-muted">Invitations, trip changes and replies will show up here.</p>
        </div>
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
