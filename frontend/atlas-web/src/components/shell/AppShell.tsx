import { Menu as MenuIcon, Search, X } from 'lucide-react'
import { AnimatePresence } from 'motion/react'
import * as m from 'motion/react-m'
import { Dialog } from 'radix-ui'
import { useState } from 'react'
import { NavLink, Outlet, useLocation } from 'react-router'
import { allNavItems, mobilePrimary } from '@/app/navigation'
import { Logo } from '@/components/brand/Logo'
import { Button } from '@/components/ui/button'
import { pageVariants } from '@/design/motion'
import { useLiveUpdates } from '@/lib/live'
import { cn } from '@/lib/utils'
import { CommandPalette } from './CommandPalette'
import { NotificationsButton, ProfileMenu } from './HeaderControls'
import { ThemeToggle } from './ThemeToggle'
import { Sidebar, SidebarNav } from './Sidebar'

export function AppShell() {
  const [searchOpen, setSearchOpen] = useState(false)
  const [drawerOpen, setDrawerOpen] = useState(false)
  const location = useLocation()
  useLiveUpdates()

  return (
    <div className="flex min-h-dvh">
      <a href="#main" className="sr-only focus:not-sr-only focus:fixed focus:left-4 focus:top-4 focus:z-[60] focus:rounded-md focus:bg-raised focus:px-4 focus:py-2">
        Skip to content
      </a>
      <Sidebar />

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="sticky top-0 z-40 flex h-16 items-center gap-3 border-b border-line bg-paper/90 px-4 backdrop-blur-sm sm:px-6">
          <Dialog.Root open={drawerOpen} onOpenChange={setDrawerOpen}>
            <Dialog.Trigger asChild>
              <Button variant="ghost" size="icon" className="lg:hidden" aria-label="Open menu">
                <MenuIcon strokeWidth={1.75} />
              </Button>
            </Dialog.Trigger>
            <Dialog.Portal>
              <Dialog.Overlay className="fixed inset-0 z-50 bg-scrim lg:hidden" />
              <Dialog.Content
                aria-describedby={undefined}
                className="fixed inset-y-0 left-0 z-50 flex w-[min(300px,85vw)] flex-col border-r border-line bg-paper shadow-lifted lg:hidden"
              >
                <div className="flex h-16 items-center justify-between px-5">
                  <Dialog.Title asChild>
                    <span><Logo /></span>
                  </Dialog.Title>
                  <Dialog.Close asChild>
                    <Button variant="ghost" size="icon" aria-label="Close menu">
                      <X strokeWidth={1.75} />
                    </Button>
                  </Dialog.Close>
                </div>
                <div className="flex-1 overflow-y-auto px-3 pb-8">
                  <SidebarNav onNavigate={() => setDrawerOpen(false)} />
                </div>
              </Dialog.Content>
            </Dialog.Portal>
          </Dialog.Root>

          <NavLink to="/" className="lg:hidden" aria-label="Atlas home">
            <Logo />
          </NavLink>

          <button
            type="button"
            onClick={() => setSearchOpen(true)}
            className="ml-auto flex h-10 w-10 items-center gap-3 rounded-md border border-line bg-raised px-3 text-sm text-ink-faint transition-colors hover:border-line-strong sm:w-72 lg:ml-0 lg:w-96"
            aria-label="Search Atlas"
          >
            <Search className="size-4 shrink-0" aria-hidden />
            <span className="hidden sm:inline">Search Atlas</span>
            <kbd className="ml-auto hidden rounded border border-line px-1.5 text-[11px] text-ink-faint sm:inline">Ctrl K</kbd>
          </button>

          <div className="flex items-center gap-1 lg:ml-auto">
            <span className="hidden sm:inline-flex"><ThemeToggle /></span>
            <NotificationsButton />
            <ProfileMenu />
          </div>
        </header>

        <main id="main" className="flex-1 pb-24 lg:pb-0">
          <AnimatePresence mode="wait" initial={false}>
            <m.div key={location.pathname} variants={pageVariants} initial="initial" animate="animate" exit="exit">
              <Outlet />
            </m.div>
          </AnimatePresence>
        </main>
      </div>

      <MobileTabBar />
      <CommandPalette open={searchOpen} onOpenChange={setSearchOpen} />
    </div>
  )
}

function MobileTabBar() {
  const items = mobilePrimary.map((p) => allNavItems.find((i) => i.path === p)!)
  return (
    <nav aria-label="Quick" className="fixed inset-x-0 bottom-0 z-40 border-t border-line bg-paper/95 pb-[env(safe-area-inset-bottom)] backdrop-blur-sm lg:hidden">
      <ul className="mx-auto grid max-w-lg grid-cols-5">
        {items.map((item) => (
          <li key={item.path}>
            <NavLink
              to={item.path}
              className={({ isActive }) =>
                cn('flex flex-col items-center gap-1 py-2.5 text-[11px]', isActive ? 'text-forest' : 'text-ink-muted')
              }
            >
              <item.icon className="size-5" strokeWidth={1.75} aria-hidden />
              {item.label.replace('AI trip planner', 'Planner').replace('Travel feed', 'Feed')}
            </NavLink>
          </li>
        ))}
      </ul>
    </nav>
  )
}
