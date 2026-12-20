import { allNavItems, type NavItem } from '@/app/navigation'

/**
 * Score a page against a query. Page names outrank descriptions, so "budget" opens
 * Budget & expenses rather than a page that merely mentions budgets.
 */
export function scorePage(item: Pick<NavItem, 'label' | 'summary'>, query: string): number {
  const q = query.trim().toLowerCase()
  if (!q) return 0
  const name = item.label.toLowerCase()
  if (name.startsWith(q)) return 100
  if (name.split(/[\s&]+/).some((word) => word.startsWith(q))) return 80
  if (name.includes(q)) return 60
  if (item.summary.toLowerCase().includes(q)) return 20
  return 0
}

/** Matching pages, best first; ties keep navigation order. */
export function rankPages(query: string, items: NavItem[] = allNavItems): NavItem[] {
  return items
    .map((item, index) => ({ item, index, score: scorePage(item, query) }))
    .filter((r) => r.score > 0)
    .sort((a, b) => b.score - a.score || a.index - b.index)
    .map((r) => r.item)
}
