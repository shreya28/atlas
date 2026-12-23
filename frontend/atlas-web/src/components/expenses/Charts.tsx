import { TriangleAlert } from 'lucide-react'
import { useState } from 'react'
import { categories, columnsByDay, money, ticks, type Ledger } from '@/lib/expenses'
import { cn } from '@/lib/utils'

/** Spending by category. Every value is written out, so the list is its own table. */
export function CategoryBars({ ledger }: { ledger: Ledger }) {
  const max = Math.max(...ledger.byCategory.map((c) => c.spent))
  return (
    <ul aria-label="Spending by category" className="space-y-4">
      {ledger.byCategory.map((c) => {
        const limit = ledger.budget.limits[c.category]
        const over = limit !== undefined && c.spent > limit
        return (
          <li key={c.category} className="break-inside-avoid">
            <div className="flex flex-wrap items-baseline justify-between gap-x-3 text-sm">
              <span className="text-ink">
                {categories[c.category]}
                {limit !== undefined && (
                  <span className={cn('ml-2', over ? 'text-danger' : 'text-ink-muted')}>
                    {over && <TriangleAlert className="mr-1 inline size-3.5 align-[-2px]" aria-hidden />}
                    {over ? 'over the limit of' : 'limit'} {money(limit, ledger.currency)}
                  </span>
                )}
              </span>
              <span className="font-medium text-ink tabular-nums">{money(c.spent, ledger.currency)}</span>
            </div>
            <div className="mt-1.5 h-2.5 rounded-r bg-forest print:[print-color-adjust:exact]" style={{ width: `${Math.max((c.spent / max) * 100, 0.5)}%` }} aria-hidden />
          </li>
        )
      })}
    </ul>
  )
}

const compact = new Intl.NumberFormat('en-IN', { notation: 'compact', maximumFractionDigits: 1 })
const plain = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 3 })

/** Spending along the trip. Point at or tap a column for its amount; the same numbers are in the table below it. */
export function DayColumns({ ledger, startDate, endDate, still = false }: { ledger: Ledger; startDate: string; endDate: string; still?: boolean }) {
  const columns = columnsByDay(ledger.byDay, startDate, endDate)
  const [active, setActive] = useState<number | null>(null)
  const scale = ticks(Math.max(...columns.map((c) => c.spent)))
  const top = scale[scale.length - 1] || 1
  const tick = (n: number) => (top >= 10_000 ? compact : plain).format(n)
  const shown = active === null ? null : columns[active]
  const every = columns.length > 20 ? 5 : columns.length > 10 ? 2 : 1

  return (
    <figure>
      <div className="relative flex h-48 gap-3" aria-hidden onPointerLeave={() => setActive(null)}>
        <div className="relative w-10 shrink-0 text-right text-xs text-ink-muted tabular-nums">
          {scale.map((n) => (
            <span key={n} className="absolute right-0 translate-y-1/2" style={{ bottom: `${(n / top) * 100}%` }}>
              {tick(n)}
            </span>
          ))}
        </div>
        <div className="relative min-w-0 flex-1">
          {scale.map((n) => (
            <div key={n} className="absolute inset-x-0 border-t border-line" style={{ bottom: `${(n / top) * 100}%` }} />
          ))}
          <div className="absolute inset-0 flex">
            {columns.map((c, i) => (
              <div key={c.label} className="flex h-full min-w-0 flex-1 items-end justify-center px-px" onPointerEnter={() => setActive(i)} onPointerDown={() => setActive(i)}>
                <div
                  className={cn('w-full max-w-6 rounded-t bg-forest print:[print-color-adjust:exact]', active !== null && active !== i && 'opacity-50')}
                  style={{ height: c.spent ? `max(${(c.spent / top) * 100}%, 2px)` : 0 }}
                />
              </div>
            ))}
          </div>
          {shown && active !== null && (
            <div
              className="pointer-events-none absolute -top-2 z-10 rounded-md border border-line bg-raised px-3 py-2 text-sm whitespace-nowrap shadow-lifted"
              style={active < columns.length / 2 ? { left: `${((active + 1) / columns.length) * 100}%` } : { right: `${(1 - active / columns.length) * 100}%` }}
            >
              <span className="block font-medium text-ink">{money(shown.spent, ledger.currency)}</span>
              <span className="block text-ink-muted">{shown.label}</span>
            </div>
          )}
        </div>
      </div>
      <div className="mt-2 flex gap-3 text-xs text-ink-muted" aria-hidden>
        <span className="w-10 shrink-0" />
        <div className="flex min-w-0 flex-1">
          {columns.map((c) => (
            <span key={c.label} className="flex min-w-0 flex-1 justify-center">
              <span className="whitespace-nowrap">{Number.isNaN(Number(c.short)) || (Number(c.short) - 1) % every === 0 ? c.short : ''}</span>
            </span>
          ))}
        </div>
      </div>
      {!still && (
        <details className="mt-3 text-sm">
          <summary className="cursor-pointer text-ink-muted hover:text-ink">Show as a table</summary>
          <DayTable ledger={ledger} startDate={startDate} endDate={endDate} />
        </details>
      )}
    </figure>
  )
}

function DayTable({ ledger, startDate, endDate }: { ledger: Ledger; startDate: string; endDate: string }) {
  return (
    <table className="mt-2 w-full text-left">
      <caption className="sr-only">Spending by day</caption>
      <thead>
        <tr className="border-b border-line text-ink-muted">
          <th scope="col" className="py-1.5 font-medium">When</th>
          <th scope="col" className="py-1.5 text-right font-medium">Spent</th>
        </tr>
      </thead>
      <tbody>
        {columnsByDay(ledger.byDay, startDate, endDate).map((c) => (
          <tr key={c.label} className="border-b border-line">
            <td className="py-1.5 text-ink">{c.label}</td>
            <td className="py-1.5 text-right text-ink tabular-nums">{money(c.spent, ledger.currency)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

/** How much of the budget is used. The words say it too, never colour alone. */
export function BudgetMeter({ spent, budget, currency }: { spent: number; budget: number; currency: string }) {
  const part = spent / budget
  const over = spent > budget
  return (
    <div>
      <div className="h-2 overflow-hidden rounded-full bg-sage-wash print:[print-color-adjust:exact]" aria-hidden>
        <div className={cn('h-full rounded-full', over ? 'bg-danger' : part >= 0.8 ? 'bg-terracotta' : 'bg-forest')} style={{ width: `${Math.min(part, 1) * 100}%` }} />
      </div>
      <p className={cn('mt-2 flex items-center gap-1.5 text-sm', over ? 'text-danger' : 'text-ink-muted')}>
        {part >= 0.8 && <TriangleAlert className="size-4 shrink-0" aria-hidden />}
        <span>
          {over
            ? `${money(Number((spent - budget).toFixed(3)), currency)} over the budget of ${money(budget, currency)}`
            : `${money(Number((budget - spent).toFixed(3)), currency)} left of ${money(budget, currency)}`}
        </span>
      </p>
    </div>
  )
}
