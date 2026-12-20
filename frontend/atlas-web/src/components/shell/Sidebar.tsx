import { NavLink } from 'react-router'
import { navigation } from '@/app/navigation'
import { Logo } from '@/components/brand/Logo'
import { cn } from '@/lib/utils'

export function SidebarNav({ onNavigate }: { onNavigate?: () => void }) {
  return (
    <nav aria-label="Main" className="flex flex-col gap-6">
      {navigation.map((group) => (
        <div key={group.label}>
          <h2 className="mb-1.5 px-3 text-xs font-medium text-ink-faint">{group.label}</h2>
          <ul className="flex flex-col gap-px">
            {group.items.map((item) => (
              <li key={item.path}>
                <NavLink
                  to={item.path}
                  onClick={onNavigate}
                  className={({ isActive }) =>
                    cn(
                      'group relative flex items-center gap-3 rounded-md px-3 py-[7px] text-sm transition-colors duration-150',
                      isActive ? 'bg-raised text-ink shadow-soft' : 'text-ink-muted hover:bg-surface hover:text-ink',
                    )
                  }
                >
                  {({ isActive }) => (
                    <>
                      {isActive && <span aria-hidden className="absolute inset-y-2 left-0 w-[3px] rounded-full bg-terracotta" />}
                      <item.icon className={cn('size-[17px]', isActive ? 'text-forest' : 'text-ink-faint group-hover:text-ink-muted')} strokeWidth={1.75} />
                      <span>{item.label}</span>
                    </>
                  )}
                </NavLink>
              </li>
            ))}
          </ul>
        </div>
      ))}
    </nav>
  )
}

export function Sidebar() {
  return (
    <aside className="sticky top-0 hidden h-dvh w-64 shrink-0 flex-col border-r border-line bg-paper lg:flex">
      <div className="flex h-16 items-center px-6">
        <NavLink to="/" aria-label="Atlas home">
          <Logo />
        </NavLink>
      </div>
      <div className="flex-1 overflow-y-auto px-3 pb-8 pt-2">
        <SidebarNav />
      </div>
    </aside>
  )
}
