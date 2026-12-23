import { useState, type ReactNode } from 'react'
import { SelectField, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { fieldErrors } from '@/lib/api'
import { categories, leftOver, money, nameOf, parseAmount, useSendOnce, type Category, type Ledger, type Transfer } from '@/lib/expenses'
import { localToday, tripApi, useTripMutation } from '@/lib/trips'

/** Records that one person paid another. Only the trip's owner can do so for two other people. */
export function PaymentDialog({ tripId, ledger, transfer, trigger }: { tripId: string; ledger: Ledger; transfer?: Transfer; trigger: ReactNode }) {
  const me = ledger.people.find((p) => p.isYou)?.id ?? ''
  const initial = () => ({
    from: transfer?.from ?? me,
    to: transfer?.to ?? ledger.people.find((p) => !p.isYou)?.id ?? '',
    amount: transfer ? String(transfer.amount) : '',
    date: localToday(),
  })
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(initial)
  const [tried, setTried] = useState(false)
  const sendOnce = useSendOnce()
  const amount = parseAmount(form.amount)
  const problems = {
    amount: amount ? undefined : 'Enter an amount above zero.',
    to: form.from === form.to ? 'Choose two different people.' : !ledger.isOwner && form.from !== me && form.to !== me ? 'You can only record payments you made or received.' : undefined,
  }
  const save = useTripMutation(() => sendOnce(`/api/v1/trips/${tripId}/settlements`, { ...form, amount }))
  const answered = save.isError ? fieldErrors(save.error) : {}
  const options = ledger.people.map((p) => (
    <option key={p.id} value={p.id}>
      {nameOf(ledger.people, p.id)}
    </option>
  ))

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(initial())
          setTried(false)
          save.reset()
        }
      }}
      trigger={trigger}
      title="Record a payment"
      description="Pay each other the way you usually do, then note it here. Atlas doesn’t move any money."
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          setTried(true)
          if (!problems.amount && !problems.to) save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <SelectField label="Who paid" value={form.from} onChange={(e) => setForm({ ...form, from: e.target.value })} error={answered.from}>
          {options}
        </SelectField>
        <SelectField label="Who received it" value={form.to} onChange={(e) => setForm({ ...form, to: e.target.value })} error={(tried ? problems.to : undefined) ?? answered.to}>
          {options}
        </SelectField>
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label={`Amount in ${ledger.currency}`} inputMode="decimal" autoComplete="off" value={form.amount} onChange={(e) => setForm({ ...form, amount: e.target.value })} error={(tried ? problems.amount : undefined) ?? answered.amount} />
          <TextField label="Date" type="date" value={form.date} max={localToday()} onChange={(e) => setForm({ ...form, date: e.target.value })} error={answered.date} />
        </div>
        <ModalError error={save.error} show={Object.keys(answered).length === 0} />
        <ModalActions busy={save.isPending} submitLabel="Record payment" />
      </form>
    </Modal>
  )
}

export function BudgetDialog({ tripId, ledger, trigger }: { tripId: string; ledger: Ledger; trigger: ReactNode }) {
  const initial = () => ({
    total: ledger.budget.total === null ? '' : String(ledger.budget.total),
    limits: Object.fromEntries(Object.keys(categories).map((c) => [c, String(ledger.budget.limits[c as Category] ?? '')])) as Record<Category, string>,
    version: ledger.budget.version,
  })
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(initial)
  const total = parseAmount(form.total)
  const limits = Object.entries(form.limits).filter(([, text]) => text.trim())
  const wrongLimit = limits.some(([, text]) => !parseAmount(text))
  const left = total === null ? 0 : leftOver(total, limits.map(([, text]) => parseAmount(text)), ledger.digits)
  const problem = form.total.trim() && !total ? 'Enter an amount above zero, or leave it empty.' : undefined
  const limitProblem = wrongLimit ? 'Each limit must be above zero, or empty.' : left < 0 ? `The limits are ${money(-left, ledger.currency)} more than the whole budget.` : undefined
  const save = useTripMutation(() =>
    tripApi(tripId).send('PUT', '/budget', { total, limits: Object.fromEntries(limits.map(([c, text]) => [c, parseAmount(text)])), version: form.version }),
  )
  const answered = save.isError ? fieldErrors(save.error) : {}

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(initial())
          save.reset()
        }
      }}
      trigger={trigger}
      title="Trip budget"
      description="For everyone together. Atlas tells you all when 80% is spent, and again when it is used up."
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          if (!problem && !limitProblem) save.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <TextField label={`Whole budget in ${ledger.currency}`} inputMode="decimal" autoComplete="off" value={form.total} onChange={(e) => setForm({ ...form, total: e.target.value })} hint="Leave it empty to have no budget." error={problem ?? answered.total} />
        <fieldset>
          <legend className="text-sm font-medium text-ink">Limits by category (optional)</legend>
          <div className="mt-2 grid gap-x-4 gap-y-3 sm:grid-cols-2">
            {Object.entries(categories).map(([c, label]) => (
              <TextField key={c} label={label} inputMode="decimal" autoComplete="off" value={form.limits[c as Category]} onChange={(e) => setForm({ ...form, limits: { ...form.limits, [c]: e.target.value } })} />
            ))}
          </div>
          {(limitProblem ?? answered.limits) && (
            <p role="alert" className="mt-2 text-sm text-danger">
              {limitProblem ?? answered.limits}
            </p>
          )}
        </fieldset>
        <ModalError error={save.error} show={Object.keys(answered).length === 0} />
        <ModalActions busy={save.isPending} submitLabel="Save budget" disabled={!!problem || !!limitProblem} />
      </form>
    </Modal>
  )
}

/** Asks before deleting an expense or a payment. */
export function DeleteDialog({ tripId, path, title, description, trigger }: { tripId: string; path: string; title: string; description: string; trigger: ReactNode }) {
  const [open, setOpen] = useState(false)
  const del = useTripMutation(() => tripApi(tripId).send('DELETE', path))
  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        del.reset()
      }}
      trigger={trigger}
      title={title}
      description={description}
    >
      <form
        className="mt-6"
        onSubmit={(e) => {
          e.preventDefault()
          del.mutate(undefined, { onSuccess: () => setOpen(false) })
        }}
      >
        <ModalError error={del.error} show />
        <ModalActions busy={del.isPending} submitLabel="Delete" danger />
      </form>
    </Modal>
  )
}
