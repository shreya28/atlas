import { ArrowRight, Download, HandCoins, Pencil, Plus, Printer, Trash2, Wallet } from 'lucide-react'
import { Link } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { BudgetMeter, CategoryBars, DayColumns } from '@/components/expenses/Charts'
import { ExpenseDialog } from '@/components/expenses/ExpenseDialog'
import { BudgetDialog, DeleteDialog, PaymentDialog } from '@/components/expenses/MoneyDialogs'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { balanceWords, categories, money, nameOf, transferWords, useLedger, type Expense, type Ledger } from '@/lib/expenses'
import { formatDate, formatDayHeading, type TripDetail } from '@/lib/trips'

export default function ExpensesTab({ trip }: { trip: TripDetail }) {
  const ledger = useLedger(trip.id)
  if (ledger.isPending) return <Skeleton className="h-64 w-full" />
  if (ledger.isError) return <LoadError title="The expenses couldn’t be loaded" error={ledger.error} onRetry={() => ledger.refetch()} />
  return <LedgerView trip={trip} ledger={ledger.data} />
}

function LedgerView({ trip, ledger }: { trip: TripDetail; ledger: Ledger }) {
  const shared = ledger.people.length > 1
  const empty = ledger.expenses.length === 0 && ledger.settlements.length === 0
  const add = ledger.canAdd && (
    <ExpenseDialog
      tripId={trip.id}
      ledger={ledger}
      trigger={
        <Button>
          <Plus aria-hidden /> Add an expense
        </Button>
      }
    />
  )
  const budget = ledger.canAdd && (
    <BudgetDialog tripId={trip.id} ledger={ledger} trigger={<Button variant="secondary">{ledger.budget.total === null ? 'Set a budget' : 'Change budget'}</Button>} />
  )

  return (
    <div>
      <div className="flex flex-wrap items-center justify-between gap-3">
        <h2 className="font-display text-display-sm text-ink">Expenses</h2>
        {!empty && (
          <div className="flex flex-wrap gap-2">
            {budget}
            {shared && (
              <PaymentDialog
                tripId={trip.id}
                ledger={ledger}
                trigger={
                  <Button variant="secondary">
                    <HandCoins aria-hidden /> Record a payment
                  </Button>
                }
              />
            )}
            {add}
          </div>
        )}
      </div>

      {empty ? (
        <>
          {ledger.budget.total !== null && (
            <p className="mt-2 text-ink-muted">
              The budget is {money(ledger.budget.total, ledger.currency)}. Nothing spent yet.
            </p>
          )}
          <EmptyState
            className="mt-6"
            icon={<Wallet className="size-6 text-forest" aria-hidden />}
            title="Nothing spent yet"
            action={
              ledger.canAdd ? (
                <div className="flex flex-wrap gap-2">
                  {add}
                  {budget}
                </div>
              ) : undefined
            }
          >
            {ledger.canAdd ? 'Add what you pay for, in any currency. Atlas works out who owes whom, to the last paisa.' : 'The people who can edit this trip can add what they pay for.'}
          </EmptyState>
        </>
      ) : (
        <>
          <div className="mt-6 grid gap-x-12 gap-y-8 border-b border-line pb-10 lg:grid-cols-[2fr_3fr]">
            <section aria-label="Total" className="min-w-0">
              <p className="text-ink-muted">Spent so far</p>
              <p className="mt-1 text-5xl font-semibold tracking-tight text-ink [overflow-wrap:anywhere]">{money(ledger.spent, ledger.currency)}</p>
              {ledger.budget.total !== null && (
                <div className="mt-4 max-w-sm">
                  <BudgetMeter spent={ledger.spent} budget={ledger.budget.total} currency={ledger.currency} />
                </div>
              )}
              {trip.currency !== ledger.currency && <p className="mt-3 text-sm text-ink-muted">Counted in {ledger.currency}, the trip’s currency when the first expense was added.</p>}
            </section>
            {shared && <SettleUp tripId={trip.id} ledger={ledger} />}
          </div>

          {ledger.expenses.length > 0 && (
            <div className="grid gap-x-12 gap-y-10 border-b border-line py-10 lg:grid-cols-2">
              <section aria-labelledby="by-category" className="min-w-0">
                <h3 id="by-category" className="mb-5 font-medium text-ink">
                  By category
                </h3>
                <CategoryBars ledger={ledger} />
              </section>
              <section aria-labelledby="by-day" className="min-w-0">
                <h3 id="by-day" className="mb-5 font-medium text-ink">
                  {trip.days.length > 31 ? 'By week of the trip' : 'By day of the trip'}, in {ledger.currency}
                </h3>
                <DayColumns ledger={ledger} startDate={trip.startDate} endDate={trip.endDate} />
              </section>
            </div>
          )}

          <section aria-labelledby="all-expenses" className="py-10">
            <div className="flex flex-wrap items-center justify-between gap-3">
              <h3 id="all-expenses" className="font-medium text-ink">
                All expenses
              </h3>
              <div className="flex flex-wrap gap-1">
                <Button asChild variant="ghost" size="sm">
                  <a href={`/api/v1/trips/${trip.id}/expenses/export.csv`} download>
                    <Download aria-hidden /> Spreadsheet
                  </a>
                </Button>
                <Button asChild variant="ghost" size="sm">
                  <Link to={`/trips/${trip.id}/report`}>
                    <Printer aria-hidden /> Report to print or save as PDF
                  </Link>
                </Button>
              </div>
            </div>
            <ExpenseList tripId={trip.id} ledger={ledger} />
          </section>

          {ledger.settlements.length > 0 && <Payments tripId={trip.id} ledger={ledger} />}
        </>
      )}
    </div>
  )
}

function SettleUp({ tripId, ledger }: { tripId: string; ledger: Ledger }) {
  const me = ledger.people.find((p) => p.isYou)
  return (
    <section aria-labelledby="settle-up" className="min-w-0">
      <h3 id="settle-up" className="font-medium text-ink">
        Settling up
      </h3>
      {ledger.toSettle.length === 0 ? (
        <p className="mt-2 text-ink-muted">Everyone is settled up.</p>
      ) : (
        <ul aria-label="Payments that settle everything" className="mt-3 divide-y divide-line rounded-lg border border-line bg-raised">
          {ledger.toSettle.map((t) => (
            <li key={`${t.from}-${t.to}`} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
              <p className="min-w-0 text-ink [overflow-wrap:anywhere]">
                {transferWords(ledger.people, t)} <span className="font-semibold whitespace-nowrap tabular-nums">{money(t.amount, ledger.currency)}</span>
              </p>
              {(ledger.isOwner || t.from === me?.id || t.to === me?.id) && (
                <PaymentDialog
                  tripId={tripId}
                  ledger={ledger}
                  transfer={t}
                  trigger={
                    <Button variant="secondary" size="sm" aria-label={`Mark as paid: ${transferWords(ledger.people, t)}`}>
                      Mark as paid
                    </Button>
                  }
                />
              )}
            </li>
          ))}
        </ul>
      )}
      <details className="mt-4">
        <summary className="cursor-pointer text-sm text-ink-muted hover:text-ink">How this adds up</summary>
        <BalanceTable ledger={ledger} />
      </details>
    </section>
  )
}

export function BalanceTable({ ledger }: { ledger: Ledger }) {
  const cell = 'py-2 pl-3 text-right tabular-nums whitespace-nowrap'
  return (
    <div className="mt-3 overflow-x-auto" tabIndex={0} role="group" aria-label="Balances">
      <table className="w-full text-left text-sm text-ink">
        <caption className="sr-only">What everyone paid, their share, and where they stand</caption>
        <thead>
          <tr className="border-b border-line text-ink-muted">
            <th scope="col" className="py-2 font-medium">Person</th>
            <th scope="col" className={cell}>Paid</th>
            <th scope="col" className={cell}>Their share</th>
            <th scope="col" className={cell}>Paid back</th>
            <th scope="col" className={cell}>Got back</th>
            <th scope="col" className={cell}>Balance</th>
          </tr>
        </thead>
        <tbody>
          {ledger.balances.map((b) => (
            <tr key={b.userId} className="border-b border-line">
              <th scope="row" className="py-2 font-normal [overflow-wrap:anywhere]">{nameOf(ledger.people, b.userId)}</th>
              <td className={cell}>{money(b.paid, ledger.currency)}</td>
              <td className={cell}>{money(b.share, ledger.currency)}</td>
              <td className={cell}>{money(b.sent, ledger.currency)}</td>
              <td className={cell}>{money(b.received, ledger.currency)}</td>
              <td className={`${cell} font-medium`}>{balanceWords(b.balance, ledger.currency, ledger.people.some((p) => p.isYou && p.id === b.userId))}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}

function ExpenseList({ tripId, ledger }: { tripId: string; ledger: Ledger }) {
  if (ledger.expenses.length === 0) return <p className="mt-3 text-ink-muted">No expenses yet.</p>
  const days = [...new Set(ledger.expenses.map((e) => e.date))].map((date) => [date, ledger.expenses.filter((e) => e.date === date)] as const)
  return (
    <div className="mt-4 space-y-6">
      {days.map(([date, expenses]) => (
        <div key={date}>
          <h4 className="text-sm font-medium text-ink-muted">{formatDayHeading(date)}</h4>
          <ul aria-label={`Expenses on ${formatDate(date)}`} className="mt-2 divide-y divide-line rounded-lg border border-line bg-raised">
            {expenses.map((e) => (
              <ExpenseRow key={e.id} tripId={tripId} ledger={ledger} expense={e} />
            ))}
          </ul>
        </div>
      ))}
    </div>
  )
}

function ExpenseRow({ tripId, ledger, expense: e }: { tripId: string; ledger: Ledger; expense: Expense }) {
  const shared = ledger.people.length > 1
  const mine = e.shares.find((s) => ledger.people.some((p) => p.isYou && p.id === s.userId))
  return (
    <li className="flex items-start justify-between gap-4 px-4 py-3">
      <div className="min-w-0">
        <p className="font-medium text-ink [overflow-wrap:anywhere]">{e.description}</p>
        <p className="mt-0.5 text-sm text-ink-muted">
          {categories[e.category]}
          {shared && `. ${nameOf(ledger.people, e.paidBy)} paid, ${sharedBy(ledger, e)}`}
          {shared && (mine ? `. Your share is ${money(mine.amountInBase, ledger.currency)}.` : '. Not shared with you.')}
        </p>
        {e.notes && <p className="mt-1 text-sm whitespace-pre-line text-ink-muted [overflow-wrap:anywhere]">{e.notes}</p>}
      </div>
      <div className="flex shrink-0 flex-col items-end gap-1 sm:flex-row sm:items-start sm:gap-3">
        <div className="text-right">
          <p className="font-medium text-ink tabular-nums">{money(e.amountInBase, ledger.currency)}</p>
          {e.currency !== ledger.currency && <p className="text-sm text-ink-muted tabular-nums">{money(e.amount, e.currency)}</p>}
        </div>
        {e.canChange && (
          <div className="-mr-2 flex">
            <ExpenseDialog
              tripId={tripId}
              ledger={ledger}
              expense={e}
              trigger={
                <Button variant="ghost" size="icon" aria-label={`Edit ${e.description}`}>
                  <Pencil aria-hidden />
                </Button>
              }
            />
            <DeleteDialog
              tripId={tripId}
              path={`/expenses/${e.id}`}
              title={`Delete “${e.description}”?`}
              description={shared ? 'This can’t be undone. What everyone owes is worked out again without it.' : 'This can’t be undone.'}
              trigger={
                <Button variant="ghost" size="icon" aria-label={`Delete ${e.description}`}>
                  <Trash2 aria-hidden />
                </Button>
              }
            />
          </div>
        )}
      </div>
    </li>
  )
}

function sharedBy(ledger: Ledger, e: Expense): string {
  if (e.shares.length === 1) return `for ${nameOf(ledger.people, e.shares[0].userId).replace(/^You$/, 'you')}`
  return `shared by ${e.shares.length} people`
}

function Payments({ tripId, ledger }: { tripId: string; ledger: Ledger }) {
  return (
    <section aria-labelledby="payments">
      <h3 id="payments" className="font-medium text-ink">
        Payments between you
      </h3>
      <ul aria-label="Payments made" className="mt-4 divide-y divide-line rounded-lg border border-line bg-raised">
        {ledger.settlements.map((s) => (
          <li key={s.id} className="flex items-center justify-between gap-4 px-4 py-3">
            <div className="flex min-w-0 items-start gap-3">
              <ArrowRight className="mt-1 size-4 shrink-0 text-ink-muted" aria-hidden />
              <div className="min-w-0">
                <p className="text-ink [overflow-wrap:anywhere]">
                  {transferWords(ledger.people, s, true)} <span className="font-medium whitespace-nowrap tabular-nums">{money(s.amount, ledger.currency)}</span>
                </p>
                <p className="text-sm text-ink-muted">{formatDate(s.date)}</p>
              </div>
            </div>
            {s.canDelete && (
              <DeleteDialog
                tripId={tripId}
                path={`/settlements/${s.id}`}
                title="Delete this payment?"
                description={`${transferWords(ledger.people, s, true)} ${money(s.amount, ledger.currency)}. Without it, that money is owed again.`}
                trigger={
                  <Button variant="ghost" size="icon" aria-label={`Delete the payment: ${transferWords(ledger.people, s, true)} ${money(s.amount, ledger.currency)}`}>
                    <Trash2 aria-hidden />
                  </Button>
                }
              />
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}
