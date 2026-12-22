import { ListChecks, LoaderCircle, RotateCcw, Trash2 } from 'lucide-react'
import { useId, useState } from 'react'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { fieldErrors } from '@/lib/api'
import { tripApi, usePacking, useTripMutation, type PackingItem, type TripDetail } from '@/lib/trips'

const suggestions = ['Clothes', 'Toiletries', 'Documents', 'Electronics', 'Medicines', 'General']

export default function PackingTab({ trip, canEdit }: { trip: TripDetail; canEdit: boolean }) {
  const packing = usePacking(trip.id)
  const unpack = useTripMutation(() => tripApi(trip.id).send('POST', '/packing/unpack-all'))

  return (
    <div className="max-w-3xl">
      <h2 className="font-display text-display-sm text-ink">Packing list</h2>
      {canEdit && <AddItem tripId={trip.id} categories={Array.from(new Set([...(packing.data ?? []).map((p) => p.category), ...suggestions]))} />}
      <div className="mt-8">
        {packing.isPending ? (
          <Skeleton className="h-40 w-full" />
        ) : packing.isError ? (
          <LoadError title="The packing list couldn’t be loaded" error={packing.error} onRetry={() => packing.refetch()} />
        ) : packing.data.length === 0 ? (
          <EmptyState icon={<ListChecks className="size-6 text-forest" aria-hidden />} title="Nothing on the list yet">
            Add what to take, grouped however suits you. Tick things off as they go in the bag.
          </EmptyState>
        ) : (
          <>
            <div className="flex flex-wrap items-center justify-between gap-3">
              <p className="text-ink-muted" role="status">
                {packing.data.filter((p) => p.isPacked).length} of {packing.data.length} packed
              </p>
              {canEdit && packing.data.some((p) => p.isPacked) && (
                <Button variant="secondary" size="sm" disabled={unpack.isPending} onClick={() => unpack.mutate()}>
                  {unpack.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <RotateCcw aria-hidden />}
                  Untick everything for the trip home
                </Button>
              )}
            </div>
            <Groups tripId={trip.id} items={packing.data} canEdit={canEdit} />
          </>
        )}
      </div>
    </div>
  )
}

function AddItem({ tripId, categories }: { tripId: string; categories: string[] }) {
  const listId = useId()
  const [text, setText] = useState('')
  const [category, setCategory] = useState('General')
  const add = useTripMutation((item: string) => tripApi(tripId).send('POST', '/packing', { text: item, category: category || null }))
  const errors = add.isError ? fieldErrors(add.error) : {}

  return (
    <form
      className="mt-6 grid gap-3 rounded-lg border border-line bg-raised p-5 sm:grid-cols-[minmax(0,1fr)_12rem_auto] sm:items-end"
      onSubmit={(e) => {
        e.preventDefault()
        // Cleared at once so the next item can be typed while this one saves; put back if it fails.
        const item = text.trim()
        if (!item) return
        setText('')
        add.mutate(item, { onError: () => setText((current) => current || item) })
      }}
    >
      <TextField label="Item" value={text} onChange={(e) => setText(e.target.value)} maxLength={120} placeholder="Rain jacket" error={errors.text} />
      <div>
        <TextField label="Group" list={listId} value={category} onChange={(e) => setCategory(e.target.value)} maxLength={40} error={errors.category} />
        <datalist id={listId}>
          {categories.map((c) => (
            <option key={c} value={c} />
          ))}
        </datalist>
      </div>
      <Button type="submit" disabled={!text.trim()}>
        {add.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
        Add
      </Button>
      {add.isError && Object.keys(errors).length === 0 && (
        <div className="sm:col-span-3">
          <FormMessage tone="error">{add.error.message}</FormMessage>
        </div>
      )}
    </form>
  )
}

function Groups({ tripId, items, canEdit }: { tripId: string; items: PackingItem[]; canEdit: boolean }) {
  const groups = Array.from(new Set(items.map((i) => i.category)))
  return (
    <div className="mt-4 space-y-6">
      {groups.map((g) => (
        <fieldset key={g}>
          <legend className="font-medium text-ink">{g}</legend>
          <ul className="mt-2 divide-y divide-line rounded-lg border border-line bg-raised">
            {items
              .filter((i) => i.category === g)
              .map((i) => (
                <PackingRow key={i.id} tripId={tripId} item={i} canEdit={canEdit} />
              ))}
          </ul>
        </fieldset>
      ))}
    </div>
  )
}

/** One item, with its own save state so ticking several quickly never mixes them up. */
function PackingRow({ tripId, item, canEdit }: { tripId: string; item: PackingItem; canEdit: boolean }) {
  // The tick shows at once (set in the same event as the click) and gives way to the server's answer.
  const [optimistic, setOptimistic] = useState<boolean | null>(null)
  const toggle = useTripMutation((isPacked: boolean) => tripApi(tripId).send('PUT', `/packing/${item.id}`, { text: item.text, category: item.category, isPacked }))
  const remove = useTripMutation(() => tripApi(tripId).send('DELETE', `/packing/${item.id}`))
  const checked = optimistic ?? item.isPacked

  return (
    <li className="px-4 py-2.5">
      <div className="flex items-center justify-between gap-3">
        <label className="flex min-w-0 flex-1 cursor-pointer items-center gap-3">
          <input
            type="checkbox"
            className="size-4 shrink-0 accent-forest"
            checked={checked}
            disabled={!canEdit}
            onChange={() => {
              const next = !checked
              setOptimistic(next)
              toggle.mutate(next, { onSettled: () => setOptimistic(null) })
            }}
          />
          <span className={checked ? 'text-ink-faint line-through' : 'text-ink'}>{item.text}</span>
        </label>
        {canEdit && (
          <Button variant="ghost" size="icon" className="size-8" aria-label={`Remove ${item.text}`} disabled={remove.isPending} onClick={() => remove.mutate()}>
            <Trash2 aria-hidden />
          </Button>
        )}
      </div>
      {(toggle.isError || remove.isError) && <FormMessage tone="error">{(toggle.error ?? remove.error)?.message}</FormMessage>}
    </li>
  )
}
