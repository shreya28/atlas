import { useMutation, useQueryClient } from '@tanstack/react-query'
import { Check, FolderPlus, LoaderCircle, Plus } from 'lucide-react'
import { Dialog } from 'radix-ui'
import { useState } from 'react'
import { Link } from 'react-router'
import { FormMessage, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { apiSend, fieldErrors } from '@/lib/api'
import { bucketKey, catalogueKey, setInCollection, useBucketMutation, useCollections, type CollectionDetail } from '@/lib/destinations'
import { useSession } from '@/lib/session'
import { cn } from '@/lib/utils'

/** Lets a signed-in person put a place into one or more of their collections, or start a new one. */
export function CollectionPicker({ slug, name, inCollections }: { slug: string; name: string; inCollections: { id: string }[] }) {
  const { data: session } = useSession()
  const [open, setOpen] = useState(false)
  if (!session?.authenticated) return null

  return (
    <Dialog.Root open={open} onOpenChange={setOpen}>
      <Dialog.Trigger asChild>
        <Button variant="secondary">
          <FolderPlus aria-hidden /> Add to a collection
        </Button>
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40" />
        <Dialog.Content className="fixed top-1/2 left-1/2 z-50 max-h-[85vh] w-[calc(100%-2.5rem)] max-w-md -translate-x-1/2 -translate-y-1/2 overflow-y-auto rounded-lg border border-line bg-paper p-6 shadow-lifted">
          <Dialog.Title className="text-lg font-medium text-ink">Add {name} to a collection</Dialog.Title>
          <Dialog.Description className="mt-1 text-sm text-ink-muted">Collections are private lists, such as “Monsoon weekends”.</Dialog.Description>
          <PickerBody slug={slug} member={new Set(inCollections.map((c) => c.id))} />
          <div className="mt-6 flex justify-end">
            <Dialog.Close asChild>
              <Button variant="secondary">Done</Button>
            </Dialog.Close>
          </div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}

function PickerBody({ slug, member }: { slug: string; member: Set<string> }) {
  const collections = useCollections()
  const toggle = useBucketMutation(setInCollection)

  if (collections.isPending) return <p className="mt-5 text-sm text-ink-muted">Loading your collections…</p>
  if (collections.isError)
    return (
      <p role="alert" className="mt-5 text-sm text-danger">
        Your collections couldn’t be loaded. {collections.error.message}
      </p>
    )

  return (
    <div className="mt-5">
      {collections.data.length > 0 && (
        <ul className="divide-y divide-line rounded-md border border-line">
          {collections.data.map((c) => {
            const pending = toggle.isPending && toggle.variables.id === c.id
            const on = pending ? toggle.variables.add : member.has(c.id)
            return (
              <li key={c.id}>
                <button
                  type="button"
                  role="checkbox"
                  aria-checked={on}
                  disabled={toggle.isPending}
                  onClick={() => toggle.mutate({ id: c.id, slug, add: !member.has(c.id) })}
                  className="flex w-full items-center gap-3 px-4 py-3 text-left hover:bg-surface disabled:opacity-70"
                >
                  <span className={cn('flex size-5 shrink-0 items-center justify-center rounded-sm border', on ? 'border-forest bg-forest text-on-forest' : 'border-line-strong bg-raised')}>
                    {pending ? <LoaderCircle className="size-3.5 animate-spin" aria-hidden /> : on && <Check className="size-3.5" aria-hidden />}
                  </span>
                  <span className="min-w-0 flex-1 truncate text-ink">{c.name}</span>
                  <span className="text-sm text-ink-faint tabular-nums">{c.placeCount}</span>
                </button>
              </li>
            )
          })}
        </ul>
      )}
      {toggle.isError && (
        <div className="mt-3">
          <FormMessage tone="error">{toggle.error.message}</FormMessage>
        </div>
      )}
      <NewCollectionForm slug={slug} first={collections.data.length === 0} />
      <p className="mt-4 text-sm text-ink-muted">
        <Link to="/bucket-list" className="text-forest underline-offset-4 hover:underline">
          Manage collections
        </Link>
      </p>
    </div>
  )
}

/** Creates a collection; with a slug, also puts that place in it. */
export function NewCollectionForm({ slug, first, onCreated }: { slug?: string; first?: boolean; onCreated?: (c: CollectionDetail) => void }) {
  const queryClient = useQueryClient()
  const [name, setName] = useState('')
  const create = useMutation({
    mutationFn: async (value: string) => {
      const created = await apiSend<CollectionDetail>('POST', '/api/v1/me/collections', { name: value })
      if (slug) await setInCollection({ id: created.id, slug, add: true })
      return created
    },
    onSuccess: (created) => {
      setName('')
      onCreated?.(created)
    },
    onSettled: () => Promise.all([queryClient.invalidateQueries({ queryKey: bucketKey }), queryClient.invalidateQueries({ queryKey: catalogueKey })]),
  })
  const error = create.isError ? (fieldErrors(create.error).name ?? create.error.message) : undefined

  return (
    <form
      className={cn('flex items-end gap-2', !first && 'mt-5')}
      onSubmit={(e) => {
        e.preventDefault()
        if (name.trim()) create.mutate(name.trim())
      }}
    >
      <TextField
        label={first ? 'Name your first collection' : 'New collection'}
        value={name}
        onChange={(e) => setName(e.target.value)}
        maxLength={60}
        placeholder="Monsoon weekends"
        error={error}
        className="flex-1"
      />
      <Button type="submit" disabled={!name.trim() || create.isPending} className="mb-px">
        {create.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <Plus aria-hidden />}
        Create
      </Button>
    </form>
  )
}
