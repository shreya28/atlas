import { Pencil, Plus } from 'lucide-react'
import { useState } from 'react'
import { SelectField, TextArea, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { fieldErrors } from '@/lib/api'
import { useEditPlan, type Plan, type PlanItem } from '@/lib/planner'
import { activityKinds, formatDayHeading, shortTime, type ActivityKind } from '@/lib/trips'

const values = (day: number, item?: PlanItem) => ({
  day,
  title: item?.title ?? '',
  kind: item?.kind ?? ('sight' as ActivityKind),
  startTime: shortTime(item?.startTime ?? null) ?? '',
  endTime: shortTime(item?.endTime ?? null) ?? '',
  place: item?.place ?? '',
  estimatedCost: item?.estimatedCost == null ? '' : String(item.estimatedCost),
  notes: item?.notes ?? '',
})

/** Adds an item to a day, or changes one by hand. No AI is involved. */
export function ItemDialog({ plan, day, item, disabled }: { plan: Plan; day: number; item?: PlanItem; disabled?: boolean }) {
  const [open, setOpen] = useState(false)
  const [form, setForm] = useState(() => values(day, item))
  const set = (patch: Partial<typeof form>) => setForm((f) => ({ ...f, ...patch }))
  const save = useEditPlan(plan)
  const errors = save.isError ? fieldErrors(save.error) : {}
  const timeError = form.endTime && form.endTime <= form.startTime ? 'The end must be after the start.' : form.endTime && !form.startTime ? 'Add a start time too.' : undefined

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setForm(values(day, item))
          save.reset()
        }
      }}
      trigger={
        item ? (
          <Button variant="ghost" size="icon" aria-label={`Edit ${item.title}`} title="Edit" disabled={disabled}>
            <Pencil aria-hidden />
          </Button>
        ) : (
          <Button variant="ghost" size="sm" aria-label={`Add to day ${day}`} disabled={disabled}>
            <Plus aria-hidden /> Add
          </Button>
        )
      }
      title={item ? 'Edit item' : 'Add to your plan'}
      srDescription={item ? `Change ${item.title}.` : `Add something to do on day ${day}.`}
      wide
    >
      <form
        className="mt-4 space-y-4"
        noValidate
        onSubmit={(e) => {
          e.preventDefault()
          if (timeError) return
          save.mutate(
            {
              op: item ? 'replace' : 'add',
              itemId: item?.id,
              day: form.day,
              title: form.title,
              kind: form.kind,
              startTime: form.startTime || null,
              endTime: form.endTime || null,
              place: form.place || null,
              estimatedCost: form.estimatedCost === '' ? null : Number(form.estimatedCost),
              notes: form.notes || null,
            },
            { onSuccess: () => setOpen(false) },
          )
        }}
      >
        <TextField label="What" value={form.title} onChange={(e) => set({ title: e.target.value })} maxLength={120} required error={errors.title} />
        <div className="grid gap-4 sm:grid-cols-2">
          <SelectField label="Day" value={form.day} onChange={(e) => set({ day: Number(e.target.value) })} error={errors.day}>
            {plan.days.map((d) => (
              <option key={d.number} value={d.number}>
                Day {d.number}, {formatDayHeading(d.date)}
              </option>
            ))}
          </SelectField>
          <SelectField label="Kind" value={form.kind} onChange={(e) => set({ kind: e.target.value as ActivityKind })} error={errors.kind}>
            {Object.entries(activityKinds).map(([k, label]) => (
              <option key={k} value={k}>
                {label}
              </option>
            ))}
          </SelectField>
        </div>
        <div className="grid grid-cols-2 gap-4">
          <TextField label="From" type="time" value={form.startTime} onChange={(e) => set({ startTime: e.target.value })} hint="Optional" error={errors.startTime} />
          <TextField label="Until" type="time" value={form.endTime} onChange={(e) => set({ endTime: e.target.value })} hint="Optional" error={timeError ?? errors.endTime} />
        </div>
        <div className="grid gap-4 sm:grid-cols-2">
          <TextField label="Where" value={form.place} onChange={(e) => set({ place: e.target.value })} maxLength={160} hint="Optional" error={errors.place} />
          <TextField
            label={`Estimated cost (${plan.currency})`}
            type="number"
            inputMode="decimal"
            min={0}
            step="0.01"
            value={form.estimatedCost}
            onChange={(e) => set({ estimatedCost: e.target.value })}
            hint="Optional. For the whole group."
            error={errors.estimatedCost}
          />
        </div>
        <TextArea label="Notes" hint="Optional" value={form.notes} onChange={(e) => set({ notes: e.target.value })} maxLength={500} rows={2} error={errors.notes} />
        <ModalError error={save.error} show={save.isError && Object.keys(errors).length === 0} />
        <ModalActions busy={save.isPending} submitLabel={item ? 'Save' : 'Add'} disabled={!form.title.trim()} />
      </form>
    </Modal>
  )
}
