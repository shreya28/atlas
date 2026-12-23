import { useState, type ReactNode } from 'react'
import { SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { fieldErrors } from '@/lib/api'
import { categories, digitsOf, leftOver, money, nameOf, parseAmount, splitMethods, useRate, useSendOnce, type Category, type Expense, type Ledger, type SplitMethod } from '@/lib/expenses'
import { formatDate, localToday, tripApi, useTripMutation } from '@/lib/trips'

const commonCurrencies = ['INR', 'USD', 'EUR', 'GBP', 'AED', 'SGD', 'THB', 'JPY', 'LKR', 'NPR', 'IDR', 'MYR', 'VND', 'AUD', 'CHF']

function start(ledger: Ledger, expense?: Expense) {
  const me = ledger.people.find((p) => p.isYou)?.id ?? ''
  return {
    description: expense?.description ?? '',
    amount: expense ? String(expense.amount) : '',
    currency: expense?.currency ?? ledger.currency,
    date: expense?.date ?? localToday(),
    category: expense?.category ?? ('food' as Category),
    paidBy: expense?.paidBy ?? me,
    rate: expense?.rateSource === 'Manual' ? String(expense.rate) : '',
    method: expense?.method ?? ('Equal' as SplitMethod),
    // Everyone in the split; the text is their amount, percentage or shares.
    split: Object.fromEntries(
      expense ? expense.shares.map((s) => [s.userId, expense.method === 'Equal' ? '' : String(s.weight)]) : ledger.people.filter((p) => p.isMember).map((p) => [p.id, '']),
    ) as Record<string, string>,
    notes: expense?.notes ?? '',
  }
}

export function ExpenseDialog({ tripId, ledger, expense, trigger }: { tripId: string; ledger: Ledger; expense?: Expense; trigger: ReactNode }) {
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(() => start(ledger, expense))
  const [version, setVersion] = useState(expense?.version)
  const [tried, setTried] = useState(false)
  const sendOnce = useSendOnce()
  const set = (patch: Partial<typeof form>) => setForm((f) => ({ ...f, ...patch }))

  const foreign = form.currency !== ledger.currency
  const complete = /^[A-Z]{3}$/.test(form.currency)
  const digits = digitsOf(form.currency)
  const amount = parseAmount(form.amount)
  const typedRate = parseAmount(form.rate)
  // Someone who has left can stay in an old expense, but not join a new one.
  const people = ledger.people.filter((p) => p.isMember || expense?.paidBy === p.id || expense?.shares.some((s) => s.userId === p.id))
  const inSplit = people.filter((p) => p.id in form.split)
  const weights = inSplit.map((p) => parseAmount(form.split[p.id]))

  const splitError =
    inSplit.length === 0
      ? 'Choose who shares this.'
      : form.method === 'Equal'
        ? undefined
        : weights.some((w) => !w)
          ? 'Give everyone in the split a number above zero, or take them out of it.'
          : form.method === 'Exact' && amount && leftOver(amount, weights, digits) !== 0
            ? 'The amounts must add up to the whole expense.'
            : form.method === 'Percent' && leftOver(100, weights, 4) !== 0
              ? 'The percentages must add up to 100.'
              : undefined
  const problems = {
    description: form.description.trim() ? undefined : 'Say what it was for.',
    amount: amount ? undefined : 'Enter an amount above zero.',
    currency: complete ? undefined : 'Use a three-letter currency code, such as INR.',
    rate: form.rate.trim() && !typedRate ? 'Enter a rate above zero.' : undefined,
    date: form.date ? undefined : 'Choose a date.',
    shares: splitError,
  }

  const save = useTripMutation(async () => {
    const body = {
      description: form.description,
      category: form.category,
      date: form.date,
      amount,
      currency: form.currency,
      rate: foreign ? typedRate : null,
      paidBy: form.paidBy,
      method: form.method,
      shares: inSplit.map((p, i) => ({ userId: p.id, weight: form.method === 'Equal' ? null : weights[i] })),
      notes: form.notes || null,
      version: version ?? null,
    }
    if (expense) await tripApi(tripId).send('PUT', `/expenses/${expense.id}`, body)
    else await sendOnce(`/api/v1/trips/${tripId}/expenses`, body)
  })
  const answered = save.isError ? fieldErrors(save.error) : {}
  const error = (field: keyof typeof problems) => (tried ? problems[field] : undefined) ?? answered[field]

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(start(ledger, expense))
          setVersion(expense?.version)
          setTried(false)
          save.reset()
        }
      }}
      trigger={trigger}
      title={expense ? 'Edit expense' : 'Add an expense'}
      srDescription="What it was for, what it cost, who paid and who shares it."
      wide
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          setTried(true)
          if (!Object.values(problems).some(Boolean)) save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <TextField label="What was it for?" value={form.description} onChange={(e) => set({ description: e.target.value })} maxLength={120} placeholder="Dinner at the beach" error={error('description')} />
        <div className="grid grid-cols-[1fr_7rem] gap-4">
          <TextField label="Amount" inputMode="decimal" autoComplete="off" value={form.amount} onChange={(e) => set({ amount: e.target.value })} error={error('amount')} />
          <TextField label="Currency" list="expense-currencies" autoComplete="off" value={form.currency} onChange={(e) => set({ currency: e.target.value.toUpperCase().slice(0, 3) })} maxLength={3} error={error('currency')} />
          <datalist id="expense-currencies">
            {[...new Set([ledger.currency, ...commonCurrencies])].map((c) => (
              <option key={c} value={c} />
            ))}
          </datalist>
        </div>
        {foreign && complete && <RateField form={form} ledger={ledger} expense={expense} amount={amount} onChange={(rate) => set({ rate })} error={error('rate')} />}
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="Date" type="date" value={form.date} onChange={(e) => set({ date: e.target.value })} error={error('date')} />
          <SelectField label="Category" value={form.category} onChange={(e) => set({ category: e.target.value as Category })} error={answered.category}>
            {Object.entries(categories).map(([key, label]) => (
              <option key={key} value={key}>
                {label}
              </option>
            ))}
          </SelectField>
        </div>
        {(people.length > 1 || expense) && (
          <>
            <div className="grid gap-4 sm:grid-cols-2">
              <SelectField label="Paid by" value={form.paidBy} onChange={(e) => set({ paidBy: e.target.value })} error={answered.paidBy}>
                {people.map((p) => (
                  <option key={p.id} value={p.id}>
                    {nameOf(people, p.id)}
                  </option>
                ))}
              </SelectField>
              <SelectField label="Split" value={form.method} onChange={(e) => set({ method: e.target.value as SplitMethod, split: Object.fromEntries(Object.keys(form.split).map((id) => [id, ''])) })}>
                {Object.entries(splitMethods).map(([key, label]) => (
                  <option key={key} value={key}>
                    {label}
                  </option>
                ))}
              </SelectField>
            </div>
            <fieldset aria-describedby="split-note">
              <legend className="text-sm font-medium text-ink">Shared by</legend>
              <ul className="mt-2 divide-y divide-line rounded-md border border-line bg-raised">
                {people.map((p) => {
                  const included = p.id in form.split
                  const name = nameOf(people, p.id)
                  return (
                    <li key={p.id} className="flex min-h-12 items-center justify-between gap-3 px-3 py-1.5">
                      <label className="flex min-w-0 flex-1 items-center gap-3 text-ink">
                        <input
                          type="checkbox"
                          className="size-4 shrink-0 accent-forest"
                          checked={included}
                          onChange={(e) => {
                            const split = { ...form.split }
                            if (e.target.checked) split[p.id] = ''
                            else delete split[p.id]
                            set({ split })
                          }}
                        />
                        <span className="[overflow-wrap:anywhere]">{name}</span>
                      </label>
                      {included && form.method !== 'Equal' && (
                        <span className="flex items-center gap-2 text-sm text-ink-muted">
                          <input
                            aria-label={`${form.method === 'Exact' ? 'Amount' : form.method === 'Percent' ? 'Percentage' : 'Shares'} for ${name}`}
                            inputMode="decimal"
                            autoComplete="off"
                            value={form.split[p.id]}
                            onChange={(e) => set({ split: { ...form.split, [p.id]: e.target.value } })}
                            className="h-9 w-24 rounded-md border border-line-strong bg-paper px-2 text-right text-base text-ink tabular-nums sm:text-sm"
                          />
                          {form.method === 'Percent' ? '%' : form.method === 'Exact' ? form.currency : ''}
                        </span>
                      )}
                    </li>
                  )
                })}
              </ul>
              <p id="split-note" role="status" className={`mt-2 text-sm ${error('shares') ? 'text-danger' : 'text-ink-muted'}`}>
                {error('shares') ?? splitNote(form.method, amount, weights, form.currency, inSplit.length)}
              </p>
            </fieldset>
          </>
        )}
        <TextArea label="Notes (optional)" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={500} rows={2} error={answered.notes} />
        <ModalError error={save.error} show={Object.keys(answered).length === 0} />
        <ModalActions busy={save.isPending} submitLabel={expense ? 'Save changes' : 'Add expense'} />
      </form>
    </Modal>
  )
}

function splitNote(method: SplitMethod, amount: number | null, weights: (number | null)[], currency: string, people: number): string {
  if (method === 'Exact') {
    if (!amount) return 'Enter the amount first.'
    const left = leftOver(amount, weights, digitsOf(currency))
    return left === 0 ? 'Adds up.' : left > 0 ? `${money(left, currency)} still to divide.` : `${money(-left, currency)} too much.`
  }
  if (method === 'Percent') {
    const left = leftOver(100, weights, 4)
    return left === 0 ? 'Adds up to 100%.' : left > 0 ? `${left}% still to divide.` : `${-left}% too much.`
  }
  if (method === 'Shares') return 'For example 2 for a couple and 1 for someone on their own.'
  if (!amount || people < 2) return ''
  const each = Number((amount / people).toFixed(digitsOf(currency)))
  return leftOver(amount, Array.from({ length: people }, () => each), digitsOf(currency)) === 0 ? `${money(each, currency)} each.` : `About ${money(each, currency)} each. The shares always add up exactly.`
}

type RateProps = { form: { currency: string; date: string; rate: string }; ledger: Ledger; expense?: Expense; amount: number | null; onChange: (rate: string) => void; error?: string }

function RateField({ form, ledger, expense, amount, onChange, error }: RateProps) {
  const reference = useRate(form.currency, ledger.currency, form.date)
  // The server keeps the rate of an expense whose day and currency stay the same.
  const kept = expense?.rateSource === 'Ecb' && expense.currency === form.currency && expense.date === form.date ? { rate: expense.rate, date: expense.rateDate ?? expense.date } : null
  const { rate: known, date: knownDate } = reference.data ?? {}
  const found = kept ?? (known && knownDate ? { rate: known, date: knownDate } : null)
  const typed = parseAmount(form.rate)
  const rate = typed || found?.rate
  const none = !found && reference.isSuccess
  const hint = [
    rate && amount ? `About ${money(Number((amount * rate).toFixed(ledger.digits)), ledger.currency)}.` : '',
    typed
      ? 'Using the rate you typed.'
      : found
        ? `Using the European Central Bank’s reference rate of ${formatDate(found.date)}: 1 ${form.currency} = ${Number(found.rate.toPrecision(6))} ${ledger.currency}. Type the rate you paid if it was different.`
        : none
          ? 'There is no reference rate for this currency and day. Type the rate you paid.'
          : reference.isError
            ? 'The reference rate couldn’t be loaded. You can type the rate you paid.'
            : 'Looking up the reference rate…',
  ]
  return <TextField label={`${ledger.currency} for 1 ${form.currency}${none ? '' : ' (optional)'}`} inputMode="decimal" autoComplete="off" value={form.rate} onChange={(e) => onChange(e.target.value)} hint={hint.filter(Boolean).join(' ')} error={error} />
}
