import { CalendarDays, Wallet } from 'lucide-react'
import { Link } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { BudgetMeter } from '@/components/expenses/Charts'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { balanceWords, money, useLedgers, type LedgerOverview } from '@/lib/expenses'
import { formatDateRange } from '@/lib/trips'

export function BudgetPage() {
  const ledgers = useLedgers()
  const used = ledgers.data?.filter((l) => l.expenses > 0 || l.budget !== null || l.yourBalance !== 0) ?? []
  const unused = ledgers.data?.filter((l) => !used.includes(l)) ?? []

  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Budget & expenses</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">What each trip costs, and what you owe or get back. Open a trip to add an expense or set its budget.</p>

      <div className="mt-8">
        {ledgers.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : ledgers.isError ? (
          <LoadError title="Your expenses couldn’t be loaded" error={ledgers.error} onRetry={() => ledgers.refetch()} />
        ) : ledgers.data.length === 0 ? (
          <EmptyState
            icon={<Wallet className="size-6 text-forest" aria-hidden />}
            title="No trips yet"
            action={
              <Button asChild>
                <Link to="/trips/new">Plan a trip</Link>
              </Button>
            }
          >
            Expenses belong to a trip. Make one, and its budget and spending show up here.
          </EmptyState>
        ) : (
          <>
            {used.length > 0 ? (
              <ul aria-label="Trips with expenses" className="space-y-3">
                {used.map((l) => (
                  <LedgerCard key={l.tripId} ledger={l} />
                ))}
              </ul>
            ) : (
              <p className="text-ink-muted">You haven’t added any expenses yet.</p>
            )}
            {unused.length > 0 && (
              <section aria-labelledby="unused" className="mt-10">
                <h2 id="unused" className="font-medium text-ink">
                  Trips without expenses
                </h2>
                <ul className="mt-3 divide-y divide-line rounded-lg border border-line bg-raised">
                  {unused.map((l) => (
                    <li key={l.tripId} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 px-5 py-3">
                      <Link to={`/trips/${l.tripId}?tab=expenses`} className="font-medium text-ink underline-offset-4 [overflow-wrap:anywhere] hover:underline">
                        {l.title}
                      </Link>
                      <span className="text-sm text-ink-muted">{formatDateRange(l.startDate, l.endDate)}</span>
                    </li>
                  ))}
                </ul>
              </section>
            )}
          </>
        )}
      </div>
    </div>
  )
}

function LedgerCard({ ledger: l }: { ledger: LedgerOverview }) {
  return (
    <li>
      <article className="relative grid gap-4 rounded-lg border border-line bg-raised p-5 transition-colors hover:border-line-strong sm:grid-cols-[1fr_16rem] sm:gap-8">
        <div className="min-w-0">
          <h2 className="font-display text-display-sm text-ink [overflow-wrap:anywhere]">
            <Link to={`/trips/${l.tripId}?tab=expenses`} className="after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none">
              {l.title}
            </Link>
          </h2>
          <p className="mt-1 inline-flex items-center gap-1.5 text-sm text-ink-muted">
            <CalendarDays className="size-4" aria-hidden />
            {formatDateRange(l.startDate, l.endDate)}
          </p>
          <p className="mt-3 font-medium text-ink">{balanceWords(l.yourBalance, l.currency, true)}</p>
        </div>
        <div>
          <p className="mb-3 text-ink">
            <span className="font-semibold">{money(l.spent, l.currency)}</span> <span className="text-ink-muted">spent</span>
          </p>
          {l.budget !== null ? <BudgetMeter spent={l.spent} budget={l.budget} currency={l.currency} /> : <p className="text-sm text-ink-muted">No budget set</p>}
        </div>
      </article>
    </li>
  )
}
