import { TriangleAlert } from 'lucide-react'
import { Columns } from '@/components/charts/Columns'
import { categories, columnsByDay, money, type Ledger } from '@/lib/expenses'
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

/** Spending along the trip. */
export function DayColumns({ ledger, startDate, endDate, still = false }: { ledger: Ledger; startDate: string; endDate: string; still?: boolean }) {
  const columns = columnsByDay(ledger.byDay, startDate, endDate).map((c) => ({ label: c.label, short: c.short, value: c.spent }))
  const every = columns.length > 20 ? 5 : columns.length > 10 ? 2 : 1
  return (
    <Columns
      columns={columns}
      format={(n) => money(n, ledger.currency)}
      caption="Spending by day"
      head={['When', 'Spent']}
      showLabel={(i) => {
        const day = Number(columns[i]!.short)
        return Number.isNaN(day) || (day - 1) % every === 0
      }}
      still={still}
    />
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
