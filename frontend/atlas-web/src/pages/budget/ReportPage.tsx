import { ArrowLeft, Printer } from 'lucide-react'
import { useEffect } from 'react'
import { Link, useParams } from 'react-router'
import { LoadError } from '@/components/destinations/States'
import { CategoryBars, DayColumns } from '@/components/expenses/Charts'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { categories, money, nameOf, transferWords, useLedger, type Ledger } from '@/lib/expenses'
import { formatDate, formatDateRange, localToday, useTrip, type TripDetail } from '@/lib/trips'
import { BalanceTable } from '@/pages/trips/ExpensesTab'

/** The whole ledger on paper. The browser prints it or saves it as a PDF, so every script comes out right. */
export function ReportPage() {
  const { id = '' } = useParams()
  const trip = useTrip(id)
  const ledger = useLedger(id)
  const failed = trip.isError ? trip : ledger.isError ? ledger : null

  return (
    <main className="mx-auto max-w-4xl px-5 py-8 sm:px-8 print:max-w-none print:p-0">
      <div className="mb-8 flex flex-wrap items-center justify-between gap-3 print:hidden">
        <Link to={`/trips/${id}?tab=expenses`} className="inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
          <ArrowLeft className="size-4" aria-hidden /> Back to the trip
        </Link>
        {trip.data && ledger.data && (
          <Button onClick={() => window.print()}>
            <Printer aria-hidden /> Print or save as PDF
          </Button>
        )}
      </div>
      {failed?.error ? (
        <LoadError title="The report couldn’t be loaded" error={failed.error} onRetry={() => failed.refetch()} />
      ) : trip.data && ledger.data ? (
        <Report trip={trip.data} ledger={ledger.data} />
      ) : (
        <Skeleton className="h-96 w-full" />
      )}
    </main>
  )
}

function Report({ trip, ledger }: { trip: TripDetail; ledger: Ledger }) {
  // The browser suggests the page's title as the file name.
  useEffect(() => {
    const before = document.title
    document.title = `${trip.title} expenses`
    return () => {
      document.title = before
    }
  }, [trip.title])
  const shared = ledger.people.length > 1
  const cell = 'py-2 pr-3 align-top'

  return (
    <article className="space-y-10 text-ink">
      <header>
        <h1 className="font-display text-display-md [overflow-wrap:anywhere]">{trip.title}</h1>
        <p className="mt-2 text-ink-muted">
          {formatDateRange(trip.startDate, trip.endDate)}. Expense report made on {formatDate(localToday())}.
        </p>
        <p className="mt-5 text-lg">
          <span className="font-semibold">{money(ledger.spent, ledger.currency)}</span> spent
          {ledger.budget.total !== null && ` of a budget of ${money(ledger.budget.total, ledger.currency)}`}, in {ledger.expenses.length} {ledger.expenses.length === 1 ? 'expense' : 'expenses'}.
        </p>
      </header>

      {ledger.expenses.length > 0 && (
        <div className="grid gap-10 sm:grid-cols-2">
          <section aria-labelledby="r-category" className="break-inside-avoid">
            <h2 id="r-category" className="mb-4 font-medium">By category</h2>
            <CategoryBars ledger={ledger} />
          </section>
          <section aria-labelledby="r-day" className="break-inside-avoid">
            <h2 id="r-day" className="mb-4 font-medium">
              {trip.days.length > 31 ? 'By week of the trip' : 'By day of the trip'}, in {ledger.currency}
            </h2>
            <DayColumns ledger={ledger} startDate={trip.startDate} endDate={trip.endDate} still />
          </section>
        </div>
      )}

      {shared && ledger.balances.length > 0 && (
        <section aria-labelledby="r-balances" className="break-inside-avoid">
          <h2 id="r-balances" className="font-medium">Balances</h2>
          <BalanceTable ledger={ledger} />
          {ledger.toSettle.length > 0 ? (
            <ul className="mt-4 list-disc space-y-1 pl-5">
              {ledger.toSettle.map((t) => (
                <li key={`${t.from}-${t.to}`}>
                  {transferWords(ledger.people, t)} {money(t.amount, ledger.currency)}
                </li>
              ))}
            </ul>
          ) : (
            <p className="mt-4 text-ink-muted">Everyone is settled up.</p>
          )}
        </section>
      )}

      {ledger.expenses.length > 0 && (
        <section aria-labelledby="r-all">
          <h2 id="r-all" className="font-medium">Expenses</h2>
          <div className="mt-3 overflow-x-auto print:overflow-visible" tabIndex={0} role="group" aria-label="All expenses">
            <table className="w-full text-left text-sm">
              <thead>
                <tr className="border-b border-line-strong text-ink-muted">
                  <th scope="col" className={`${cell} font-medium`}>Date</th>
                  <th scope="col" className={`${cell} font-medium`}>What</th>
                  <th scope="col" className={`${cell} font-medium`}>Category</th>
                  {shared && <th scope="col" className={`${cell} font-medium`}>Paid by</th>}
                  <th scope="col" className="py-2 text-right font-medium">Amount</th>
                </tr>
              </thead>
              <tbody>
                {[...ledger.expenses].reverse().map((e) => (
                  <tr key={e.id} className="break-inside-avoid border-b border-line">
                    <td className={`${cell} whitespace-nowrap`}>{formatDate(e.date)}</td>
                    <td className={`${cell} [overflow-wrap:anywhere]`}>
                      {e.description}
                      {e.currency !== ledger.currency && (
                        <span className="block text-ink-muted">
                          {money(e.amount, e.currency)} at {Number(e.rate.toPrecision(6))}
                          {e.rateSource === 'Ecb' && e.rateDate ? `, ECB rate of ${formatDate(e.rateDate)}` : ', rate typed in'}
                        </span>
                      )}
                    </td>
                    <td className={cell}>{categories[e.category]}</td>
                    {shared && <td className={`${cell} [overflow-wrap:anywhere]`}>{nameOf(ledger.people, e.paidBy)}</td>}
                    <td className="py-2 text-right align-top whitespace-nowrap tabular-nums">{money(e.amountInBase, ledger.currency)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </section>
      )}

      {ledger.settlements.length > 0 && (
        <section aria-labelledby="r-payments" className="break-inside-avoid">
          <h2 id="r-payments" className="font-medium">Payments between people</h2>
          <ul className="mt-3 space-y-1">
            {[...ledger.settlements].reverse().map((s) => (
              <li key={s.id}>
                {formatDate(s.date)}: {transferWords(ledger.people, s, true)} {money(s.amount, ledger.currency)}
              </li>
            ))}
          </ul>
        </section>
      )}
    </article>
  )
}
