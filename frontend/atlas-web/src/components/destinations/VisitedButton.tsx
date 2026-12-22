import { CalendarCheck, LoaderCircle } from 'lucide-react'
import { Dialog } from 'radix-ui'
import { useState } from 'react'
import { SelectField, FormMessage } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { useBucketMutation } from '@/lib/destinations'
import { setVisited } from '@/lib/map'
import { useSession } from '@/lib/session'

/** "I've been here", with an optional year. Signed-in only; guests see nothing (the Save button already invites them). */
export function VisitedButton({ slug, name, visited }: { slug: string; name: string; visited: { year: number | null } | null }) {
  const { data: session } = useSession()
  const [open, setOpen] = useState(false)
  const [year, setYear] = useState('')
  const mutation = useBucketMutation(setVisited)
  const [thisYear] = useState(() => new Date().getFullYear())
  if (!session?.authenticated) return null

  const years = Array.from({ length: 80 }, (_, i) => thisYear - i)
  const label = visited ? (visited.year ? `Visited in ${visited.year}` : 'Visited') : 'I’ve been here'

  return (
    <Dialog.Root
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        if (o) {
          setYear(visited?.year ? String(visited.year) : '')
          mutation.reset()
        }
      }}
    >
      <Dialog.Trigger asChild>
        <Button variant="secondary" aria-pressed={visited !== null}>
          <CalendarCheck aria-hidden className={visited ? 'text-forest' : undefined} /> {label}
        </Button>
      </Dialog.Trigger>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-50 bg-ink/40" />
        <Dialog.Content className="fixed top-1/2 left-1/2 z-50 w-[calc(100%-2.5rem)] max-w-sm -translate-x-1/2 -translate-y-1/2 rounded-lg border border-line bg-paper p-6 shadow-lifted">
          <Dialog.Title className="text-lg font-medium text-ink">{visited ? `Your visit to ${name}` : `When did you go to ${name}?`}</Dialog.Title>
          <Dialog.Description className="mt-1 text-sm text-ink-muted">The year is optional. Only you can see this.</Dialog.Description>
          <form
            className="mt-5 space-y-4"
            onSubmit={(e) => {
              e.preventDefault()
              mutation.mutate({ slug, visited: true, year: year ? Number(year) : null }, { onSuccess: () => setOpen(false) })
            }}
          >
            <SelectField label="Year" value={year} onChange={(e) => setYear(e.target.value)}>
              <option value="">I’d rather not say</option>
              {years.map((y) => (
                <option key={y} value={y}>
                  {y}
                </option>
              ))}
            </SelectField>
            {mutation.isError && <FormMessage tone="error">{mutation.error.message}</FormMessage>}
            <div className="flex flex-wrap justify-end gap-2">
              {visited && (
                <Button
                  type="button"
                  variant="ghost"
                  className="mr-auto"
                  disabled={mutation.isPending}
                  onClick={() => mutation.mutate({ slug, visited: false }, { onSuccess: () => setOpen(false) })}
                >
                  Remove from visited
                </Button>
              )}
              <Dialog.Close asChild>
                <Button type="button" variant="secondary">
                  Cancel
                </Button>
              </Dialog.Close>
              <Button type="submit" disabled={mutation.isPending}>
                {mutation.isPending && <LoaderCircle className="animate-spin" aria-hidden />}
                {visited ? 'Save' : 'Mark as visited'}
              </Button>
            </div>
          </form>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  )
}
