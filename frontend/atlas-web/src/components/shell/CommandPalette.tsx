import { Command } from 'cmdk'
import { Search } from 'lucide-react'
import { Dialog } from 'radix-ui'
import { useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router'
import { navigation, type NavItem } from '@/app/navigation'
import { rankPages } from './search-ranking'

type Props = { open: boolean; onOpenChange: (open: boolean) => void }

const itemClass =
  'flex cursor-default items-center gap-3 rounded-md px-3 py-2.5 text-sm text-ink data-[selected=true]:bg-surface'
const groupClass =
  '[&_[cmdk-group-heading]]:px-3 [&_[cmdk-group-heading]]:pb-1 [&_[cmdk-group-heading]]:pt-3 [&_[cmdk-group-heading]]:text-xs [&_[cmdk-group-heading]]:text-ink-faint'

/**
 * Global search. In M1 it searches the pages of Atlas; destinations, trips and travellers
 * join as those modules ship (M3+). Ranking is ours (see search-ranking.ts), not cmdk's.
 */
export function CommandPalette({ open, onOpenChange }: Props) {
  const navigate = useNavigate()
  const [query, setQuery] = useState('')
  const results = useMemo(() => rankPages(query), [query])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if ((e.key === 'k' || e.key === 'K') && (e.metaKey || e.ctrlKey)) {
        e.preventDefault()
        onOpenChange(!open)
      }
      if (e.key === '/' && !open && !(e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement)) {
        e.preventDefault()
        onOpenChange(true)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open, onOpenChange])

  const handleOpenChange = (next: boolean) => {
    if (!next) setQuery('')
    onOpenChange(next)
  }

  const go = (path: string) => {
    handleOpenChange(false)
    navigate(path)
  }

  const renderItem = (item: NavItem) => (
    <Command.Item key={item.path} value={item.path} onSelect={() => go(item.path)} className={itemClass}>
      <item.icon className="size-4 shrink-0 text-ink-faint" strokeWidth={1.75} aria-hidden />
      <span className="shrink-0 font-medium">{item.label}</span>
      <span className="truncate text-ink-faint">{item.summary}</span>
    </Command.Item>
  )

  return (
    <Dialog.Root open={open} onOpenChange={handleOpenChange}>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-scrim" />
        <Dialog.Content
          aria-describedby={undefined}
          className="fixed left-1/2 top-[12vh] z-50 w-[min(640px,calc(100vw-2rem))] -translate-x-1/2 overflow-hidden rounded-lg border border-line bg-raised shadow-lifted"
        >
          <Dialog.Title className="sr-only">Search Atlas</Dialog.Title>
          <Command label="Search Atlas" loop shouldFilter={false}>
            <div className="flex items-center gap-3 border-b border-line px-4">
              <Search className="size-4 text-ink-faint" aria-hidden />
              <Command.Input
                autoFocus
                value={query}
                onValueChange={setQuery}
                placeholder="Search pages in Atlas"
                className="h-14 w-full bg-transparent text-base text-ink placeholder:text-ink-faint focus:outline-none"
              />
            </div>
            <Command.List className="max-h-[min(420px,60vh)] overflow-y-auto p-2">
              {query.trim() === '' ? (
                navigation.map((group) => (
                  <Command.Group key={group.label} heading={group.label} className={groupClass}>
                    {group.items.map(renderItem)}
                  </Command.Group>
                ))
              ) : results.length === 0 ? (
                <p className="px-3 py-10 text-center text-sm text-ink-muted">
                  No pages match “{query.trim()}”. Searching destinations arrives with Discover.
                </p>
              ) : (
                <Command.Group heading="Pages" className={groupClass}>
                  {results.map(renderItem)}
                </Command.Group>
              )}
            </Command.List>
            <div className="flex items-center justify-between border-t border-line px-4 py-2.5 text-xs text-ink-faint">
              <span>Enter to open, Esc to close</span>
              <span className="hidden sm:inline">Ctrl K or / from anywhere</span>
            </div>
          </Command>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}
