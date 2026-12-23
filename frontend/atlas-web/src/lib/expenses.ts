import { useQuery } from '@tanstack/react-query'
import { useRef } from 'react'
import { apiGet, apiSend } from './api'
import { addDays, daysBetween, formatDate, formatDayHeading, tripsKey } from './trips'

// ---- Types (mirror the API's contracts) ----

export const categories = {
  stay: 'Stays',
  transport: 'Getting around',
  food: 'Food and drink',
  activities: 'Activities',
  shopping: 'Shopping',
  fees: 'Visas and fees',
  other: 'Other',
} as const
export type Category = keyof typeof categories

export const splitMethods = {
  Equal: 'Equally',
  Exact: 'By exact amounts',
  Percent: 'By percentage',
  Shares: 'By shares',
} as const
export type SplitMethod = keyof typeof splitMethods

export type LedgerPerson = { id: string; name: string; isMember: boolean; isYou: boolean }
export type Expense = {
  id: string
  description: string
  category: Category
  date: string
  amount: number
  currency: string
  rate: number
  rateSource: 'SameCurrency' | 'Ecb' | 'Manual'
  rateDate: string | null
  amountInBase: number
  paidBy: string
  addedBy: string
  method: SplitMethod
  notes: string | null
  shares: { userId: string; weight: number; amountInBase: number }[]
  canChange: boolean
  version: number
}
export type Settlement = { id: string; from: string; to: string; amount: number; date: string; recordedBy: string; canDelete: boolean }
export type Balance = { userId: string; paid: number; share: number; sent: number; received: number; balance: number }
export type Transfer = { from: string; to: string; amount: number }
export type Budget = { total: number | null; limits: Partial<Record<Category, number>>; version: number }

export type Ledger = {
  currency: string
  digits: number
  canAdd: boolean
  isOwner: boolean
  budget: Budget
  spent: number
  byCategory: { category: Category; spent: number }[]
  byDay: { date: string; spent: number }[]
  people: LedgerPerson[]
  balances: Balance[]
  toSettle: Transfer[]
  expenses: Expense[]
  settlements: Settlement[]
}

export type LedgerOverview = { tripId: string; title: string; startDate: string; endDate: string; currency: string; spent: number; budget: number | null; yourBalance: number; expenses: number }
/** `rate` and `date` are null when the ECB has none for that currency and day. */
export type Rate = { from: string; to: string; rate: number | null; date: string | null; source: string }

// ---- Queries ----

export function useLedger(tripId: string, enabled = true) {
  return useQuery({ queryKey: [...tripsKey, 'expenses', tripId], queryFn: () => apiGet<Ledger>(`/api/v1/trips/${tripId}/expenses`), enabled })
}

export function useLedgers() {
  return useQuery({ queryKey: [...tripsKey, 'ledgers'], queryFn: () => apiGet<LedgerOverview[]>('/api/v1/expenses') })
}

/** The reference rate for a day. Asked only for complete input; a rate of the past never changes. */
export function useRate(from: string, to: string, on: string) {
  return useQuery({
    queryKey: ['rate', from, to, on],
    queryFn: () => apiGet<Rate>(`/api/v1/exchange-rates?from=${from}&to=${to}&on=${on}`),
    enabled: /^[A-Z]{3}$/.test(from) && from !== to && /^\d{4}-\d\d-\d\d$/.test(on),
    staleTime: 60 * 60 * 1000,
  })
}

/**
 * Sends something new with an Idempotency-Key. Sending the same content again after a lost connection reuses the key, so
 * it is added once; changed content gets a new key.
 */
export function useSendOnce() {
  const last = useRef<{ content: string; key: string } | null>(null)
  return async (path: string, body: unknown) => {
    const content = JSON.stringify([path, body])
    if (last.current?.content !== content) last.current = { content, key: crypto.randomUUID() }
    await apiSend('POST', path, body, { 'Idempotency-Key': last.current.key })
    last.current = null // Adding the same thing twice on purpose is fine.
  }
}

// ---- Money ----

const noDecimals = new Set(['BIF', 'CLP', 'DJF', 'GNF', 'ISK', 'JPY', 'KMF', 'KRW', 'PYG', 'RWF', 'UGX', 'VND', 'VUV', 'XAF', 'XOF', 'XPF'])
const threeDecimals = new Set(['BHD', 'IQD', 'JOD', 'KWD', 'LYD', 'OMR', 'TND'])

/** Digits after the decimal point, as the server counts them (ISO 4217; browsers disagree on a few). */
export const digitsOf = (currency: string) => (noDecimals.has(currency) ? 0 : threeDecimals.has(currency) ? 3 : 2)

/** Exact to the smallest unit; whole amounts without ".00". */
export function money(amount: number, currency: string): string {
  const digits = Number.isInteger(amount) ? 0 : digitsOf(currency)
  try {
    return new Intl.NumberFormat('en-IN', { style: 'currency', currency, minimumFractionDigits: digits, maximumFractionDigits: digits }).format(amount)
  } catch {
    return `${amount.toFixed(digits)} ${currency}`
  }
}

/** A typed amount, or null. Accepts "1,25,000.50"; refuses anything unclear. */
export function parseAmount(text: string): number | null {
  const clean = text.trim().replace(/(?<=\d),(?=\d{2,3}(\D|$))/g, '')
  return /^\d{1,12}(\.\d{1,12})?$|^\.\d{1,12}$/.test(clean) ? Number(clean) : null
}

/** What is still to be divided, without floating-point dust. */
export function leftOver(total: number, parts: readonly (number | null)[], digits: number): number {
  const unit = 10 ** digits
  return (Math.round(total * unit) - parts.reduce<number>((sum, p) => sum + Math.round((p ?? 0) * unit), 0)) / unit
}

// ---- Words and shapes ----

export const nameOf = (people: readonly LedgerPerson[], id: string) => {
  const person = people.find((p) => p.id === id)
  return person?.isYou ? 'You' : (person?.name ?? 'Former member')
}

/** "You pay Asha Rao", "Asha Rao pays you". */
export function transferWords(people: readonly LedgerPerson[], t: { from: string; to: string }, past = false): string {
  const from = nameOf(people, t.from)
  const to = nameOf(people, t.to)
  return `${from} ${past ? 'paid' : from === 'You' ? 'pay' : 'pays'} ${to === 'You' ? 'you' : to}`
}

export function balanceWords(balance: number, currency: string, you: boolean): string {
  if (balance === 0) return 'Settled up'
  const amount = money(Math.abs(balance), currency)
  if (balance > 0) return `${you ? 'You get' : 'Gets'} back ${amount}`
  return `${you ? 'You owe' : 'Owes'} ${amount}`
}

export type Column = { label: string; short: string; spent: number }

/**
 * Spending along the trip: one column a day (or a week on trips over a month), and one for everything paid before and
 * after it, because flights are often booked months ahead.
 */
export function columnsByDay(byDay: readonly { date: string; spent: number }[], start: string, end: string): Column[] {
  const days = daysBetween(start, end) + 1
  const step = days > 31 ? 7 : 1
  const count = Math.ceil(days / step)
  const inside: Column[] = Array.from({ length: count }, (_, i) => {
    const from = addDays(start, i * step)
    return step === 1
      ? { label: formatDayHeading(from), short: String(i + 1), spent: 0 }
      : { label: `Week ${i + 1}, from ${formatDate(from)}`, short: String(i + 1), spent: 0 }
  })
  const before: Column = { label: 'Before the trip', short: 'Before', spent: 0 }
  const after: Column = { label: 'After the trip', short: 'After', spent: 0 }
  for (const d of byDay) {
    const at = daysBetween(start, d.date)
    const column = at < 0 ? before : at >= days ? after : inside[Math.floor(at / step)]
    column.spent += d.spent
  }
  return [...(before.spent ? [before] : []), ...inside, ...(after.spent ? [after] : [])]
}

/** Round numbers for an axis from zero to at least `max`, in two to four steps. */
export function ticks(max: number): number[] {
  if (!(max > 0)) return [0]
  const rough = max / 3
  const power = 10 ** Math.floor(Math.log10(rough))
  const step = [1, 2, 5, 10].map((m) => m * power).find((s) => s >= rough * 0.999) ?? 10 * power
  return Array.from({ length: Math.ceil(max / step - 1e-9) + 1 }, (_, i) => i * step)
}
