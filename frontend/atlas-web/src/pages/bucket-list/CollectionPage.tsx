import { useMutation, useQueryClient } from '@tanstack/react-query'
import { ArrowLeft, LoaderCircle, Pencil, Route, Share2, Trash2, X } from 'lucide-react'
import { Dialog } from 'radix-ui'
import { useState } from 'react'
import { Link, useNavigate, useParams } from 'react-router'
import { ListDialog } from '@/components/community/Dialogs'
import { PlaceCard, PlaceCardSkeleton, PlaceGrid } from '@/components/destinations/PlaceCard'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { FormMessage, TextArea, TextField } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { ApiError, apiSend, fieldErrors } from '@/lib/api'
import { bucketKey, catalogueKey, setInCollection, useBucketMutation, useCollection, type CollectionDetail } from '@/lib/destinations'

export function CollectionPage() {
  const { id = '' } = useParams()
  const collection = useCollection(id)

  return (
    <div className="mx-auto max-w-7xl px-5 py-8 sm:px-8 lg:py-12">
      <Link to="/bucket-list" className="mb-6 inline-flex items-center gap-1.5 text-sm text-ink-muted hover:text-ink">
        <ArrowLeft className="size-4" aria-hidden /> Bucket list
      </Link>
      {collection.isPending ? (
        <div data-testid="collection-loading">
          <Skeleton className="h-12 w-1/2" />
          <PlaceGrid className="mt-10">
            <PlaceCardSkeleton />
            <PlaceCardSkeleton />
          </PlaceGrid>
        </div>
      ) : collection.isError ? (
        collection.error instanceof ApiError && collection.error.status === 404 ? (
          <EmptyState
            title="We couldn’t find that collection"
            action={
              <Button asChild>
                <Link to="/bucket-list">Back to your bucket list</Link>
              </Button>
            }
          >
            It may have been deleted.
          </EmptyState>
        ) : (
          <LoadError title="This collection couldn’t be loaded" error={collection.error} onRetry={() => collection.refetch()} />
        )
      ) : (
        <CollectionView collection={collection.data} />
      )}
    </div>
  )
}

function CollectionView({ collection }: { collection: CollectionDetail }) {
  const remove = useBucketMutation(setInCollection)
  const navigate = useNavigate()
  const [sharing, setSharing] = useState(false)
  return (
    <>
      <header className="flex flex-col gap-5 border-b border-line pb-8 sm:flex-row sm:items-start sm:justify-between">
        <div className="min-w-0">
          <h1 className="font-display text-display-md text-ink [overflow-wrap:anywhere]">{collection.name}</h1>
          {collection.description && <p className="mt-2 max-w-2xl text-lg text-ink-muted">{collection.description}</p>}
          <p className="mt-2 text-sm text-ink-faint">
            {collection.places.length} {collection.places.length === 1 ? 'place' : 'places'}. Private to you.
          </p>
          {collection.places.length >= 2 && (
            <Link to={`/map?route=${collection.id}&layers=none`} className="mt-3 inline-flex items-center gap-1.5 font-medium text-forest underline-offset-4 hover:underline">
              <Route className="size-4" aria-hidden /> Show the route on the map
            </Link>
          )}
        </div>
        <div className="flex shrink-0 flex-wrap gap-2">
          {collection.places.length > 0 && (
            <Button variant="secondary" onClick={() => setSharing(true)}>
              <Share2 aria-hidden /> Share a copy
            </Button>
          )}
          <ListDialog open={sharing} onOpenChange={setSharing} name={collection.name} places={collection.places.map((p) => p.slug)} onSaved={(id) => navigate(`/collections/${id}`)} />
          <EditDialog collection={collection} />
          <DeleteDialog collection={collection} />
        </div>
      </header>

      {remove.isError && (
        <div className="mt-6">
          <FormMessage tone="error">{remove.error.message}</FormMessage>
        </div>
      )}

      <div className="mt-8">
        {collection.places.length === 0 ? (
          <EmptyState
            title="No places in this collection yet"
            action={
              <Button asChild>
                <Link to="/destinations">Browse destinations</Link>
              </Button>
            }
          >
            Open any place and choose “Add to a collection”.
          </EmptyState>
        ) : (
          <PlaceGrid>
            {collection.places.map((p) => (
              <PlaceCard
                key={p.slug}
                place={p}
                extra={
                  <Button
                    type="button"
                    variant="ghost"
                    size="icon"
                    className="relative z-10"
                    aria-label={`Remove ${p.name} from ${collection.name}`}
                    title={`Remove from ${collection.name}`}
                    disabled={remove.isPending}
                    onClick={() => remove.mutate({ id: collection.id, slug: p.slug, add: false })}
                  >
                    {remove.isPending && remove.variables.slug === p.slug ? <LoaderCircle className="animate-spin" aria-hidden /> : <X aria-hidden />}
                  </Button>
                }
              />
            ))}
          </PlaceGrid>
        )}
      </div>
    </>
  )
}

function EditDialog({ collection }: { collection: CollectionDetail }) {
  const queryClient = useQueryClient()
  const [open, setOpen] = useState(false)
  const [name, setName] = useState(collection.name)
  const [description, setDescription] = useState(collection.description ?? '')
  const save = useMutation({
    mutationFn: () => apiSend('PUT', `/api/v1/me/collections/${collection.id}`, { name, description }),
    onSuccess: async () => {
      await Promise.all([queryClient.invalidateQueries({ queryKey: bucketKey }), queryClient.invalidateQueries({ queryKey: catalogueKey })])
      setOpen(false)
    },
  })
  const errors = save.isError ? fieldErrors(save.error) : {}

  return (
    <Dialog.Root
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setName(collection.name)
          setDescription(collection.description ?? '')
          save.reset()
        }
      }}
    >
      <Dialog.Trigger asChild>
        <Button variant="secondary">
          <Pencil aria-hidden /> Rename
        </Button>
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40" />
        <Dialog.Content className="fixed top-1/2 left-1/2 z-50 w-[calc(100%-2.5rem)] max-w-md -translate-x-1/2 -translate-y-1/2 rounded-lg border border-line bg-paper p-6 shadow-lifted">
          <Dialog.Title className="text-lg font-medium text-ink">Rename collection</Dialog.Title>
          <Dialog.Description className="sr-only">Change the name and description of this collection.</Dialog.Description>
          <form
            className="mt-4 space-y-4"
            onSubmit={(e) => {
              e.preventDefault()
              save.mutate()
            }}
          >
            <TextField label="Name" value={name} onChange={(e) => setName(e.target.value)} maxLength={60} required error={errors.name} />
            <TextArea label="Description" hint="Optional." value={description} onChange={(e) => setDescription(e.target.value)} maxLength={280} rows={3} error={errors.description} />
            {save.isError && !errors.name && !errors.description && <FormMessage tone="error">{save.error.message}</FormMessage>}
            <div className="flex justify-end gap-2">
              <Dialog.Close asChild>
                <Button type="button" variant="secondary">
                  Cancel
                </Button>
              </Dialog.Close>
              <Button type="submit" disabled={save.isPending || !name.trim()}>
                {save.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
                Save changes
              </Button>
            </div>
          </form>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}

function DeleteDialog({ collection }: { collection: CollectionDetail }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const del = useMutation({
    mutationFn: () => apiSend('DELETE', `/api/v1/me/collections/${collection.id}`),
    onSuccess: async () => {
      queryClient.removeQueries({ queryKey: [...bucketKey, 'collection', collection.id] })
      await Promise.all([queryClient.invalidateQueries({ queryKey: bucketKey }), queryClient.invalidateQueries({ queryKey: catalogueKey })])
      navigate('/bucket-list', { replace: true })
    },
  })

  return (
    <Dialog.Root onOpenChange={() => del.reset()}>
      <Dialog.Trigger asChild>
        <Button variant="secondary">
          <Trash2 aria-hidden /> Delete
        </Button>
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40" />
        <Dialog.Content className="fixed top-1/2 left-1/2 z-50 w-[calc(100%-2.5rem)] max-w-md -translate-x-1/2 -translate-y-1/2 rounded-lg border border-line bg-paper p-6 shadow-lifted">
          <Dialog.Title className="text-lg font-medium text-ink">Delete “{collection.name}”?</Dialog.Title>
          <Dialog.Description className="mt-2 text-ink-muted">
            The list goes for good. The places stay in the catalogue, and any you saved stay in your bucket list.
          </Dialog.Description>
          {del.isError && (
            <div className="mt-4">
              <FormMessage tone="error">{del.error.message}</FormMessage>
            </div>
          )}
          <div className="mt-6 flex justify-end gap-2">
            <Dialog.Close asChild>
              <Button variant="secondary">Keep it</Button>
            </Dialog.Close>
            <Button className="bg-danger text-paper hover:bg-danger/90" disabled={del.isPending} onClick={() => del.mutate()}>
              {del.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
              Delete collection
            </Button>
          </div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}
