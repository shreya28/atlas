import { Bell, LogIn, Monitor, Moon, Settings, Sun, UserRound } from 'lucide-react'
import { useNavigate } from 'react-router'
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

  return (
    <Menu>
      <MenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label="Account and appearance" className="rounded-full">
          <span className="grid size-8 place-items-center rounded-full border border-line-strong bg-surface text-ink-muted">
            <UserRound className="size-4" strokeWidth={1.75} />
          </span>
        </Button>
      </MenuTrigger>
      <MenuContent align="end">
        <div className="px-2.5 py-2">
          <p className="text-sm font-medium">You’re browsing as a guest</p>
          <p className="text-sm text-ink-muted">Accounts arrive in the next release.</p>
        </div>
        <MenuSeparator />
        <MenuItem onSelect={() => navigate('/sign-in')}>
          <LogIn /> Sign in or create an account
        </MenuItem>
        <MenuItem onSelect={() => navigate('/profile')}>
          <UserRound /> Profile
        </MenuItem>
        <MenuItem onSelect={() => navigate('/settings')}>
          <Settings /> Settings
        </MenuItem>
        <MenuSeparator />
        <MenuLabel>Appearance</MenuLabel>
        <MenuRadioGroup value={preference} onValueChange={(v) => setPreference(v as ThemePreference)}>
          {themeOptions.map((o) => (
            <MenuRadioItem key={o.value} value={o.value}>
              <o.icon /> {o.label}
            </MenuRadioItem>
          ))}
        </MenuRadioGroup>
      </MenuContent>
    </Menu>
  )
}
