import { useQuery } from '@tanstack/react-query'
import { LoaderCircle, Plus, Search } from 'lucide-react'
import { useDeferredValue, useId, useState } from 'react'
import { apiGet } from '@/lib/api'
import { searchQueryString, type DestinationCard, type DestinationPage } from '@/lib/destinations'

/**
 * Finds catalogue places by name. Results are plain buttons in a list (not a custom combobox), so the
 * keyboard and screen readers work as everywhere else; the number of matches is announced.
 */
export function PlacePicker({ label, exclude, onPick, disabled }: { label: string; exclude: readonly string[]; onPick: (place: DestinationCard) => void; disabled?: boolean }) {
  const id = useId()
  const [text, setText] = useState('')
  const q = useDeferredValue(text.trim())
  const results = useQuery({
    queryKey: ['catalogue', 'picker', q],
    queryFn: () => apiGet<DestinationPage>(`/api/v1/destinations${searchQueryString({ q, limit: 6 })}`),
    enabled: q.length >= 2,
    staleTime: 60_000,
  })
  const items = (results.data?.items ?? []).filter((p) => !exclude.includes(p.slug))

  return (
    <div>
      <label htmlFor={id} className="block text-sm font-medium text-ink">
        {label}
      </label>
      <div className="relative mt-1.5">
        <Search className="pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2 text-ink-faint" aria-hidden />
        <input
          id={id}
          type="search"
          value={text}
          disabled={disabled}
          onChange={(e) => setText(e.target.value)}
          placeholder="Search places, such as Jaipur"
          aria-describedby={`${id}-status`}
          className="h-11 w-full rounded-md border border-line-strong bg-raised pr-3 pl-9 text-base text-ink placeholder:text-ink-faint hover:border-ink-faint sm:h-10 sm:text-sm"
        />
      </div>
      <p id={`${id}-status`} role="status" className="mt-1.5 text-sm text-ink-muted">
        {q.length < 2
          ? 'Type two or more letters.'
          : results.isFetching
            ? 'Searching…'
            : results.isError
              ? 'Search isn’t working right now. Try again in a moment.'
              : items.length === 0
                ? 'No places match. Check the spelling, or add it later by name.'
                : `${items.length} ${items.length === 1 ? 'match' : 'matches'}.`}
      </p>
      {q.length >= 2 && items.length > 0 && (
        <ul aria-label="Matching places" className="mt-2 divide-y divide-line rounded-md border border-line bg-raised">
          {items.map((p) => (
            <li key={p.slug}>
              <button
                type="button"
                disabled={disabled}
                onClick={() => {
                  onPick(p)
                  setText('')
                }}
                className="flex w-full items-center justify-between gap-3 px-3 py-2.5 text-left text-sm hover:bg-surface focus-visible:bg-surface disabled:opacity-60"
              >
                <span>
                  <span className="font-medium text-ink">{p.name}</span>
                  <span className="text-ink-muted">, {p.countryName}</span>
                </span>
                {disabled ? <LoaderCircle className="size-4 animate-spin text-ink-faint" aria-hidden /> : <Plus className="size-4 text-forest" aria-hidden />}
                <span className="sr-only">Add</span>
              </button>
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
