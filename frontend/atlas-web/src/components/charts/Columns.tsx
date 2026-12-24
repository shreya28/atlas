import { useState, type ReactNode } from 'react'
import { ticks } from '@/lib/expenses'
import { cn } from '@/lib/utils'

export type Column = { label: string; short: string; value: number }

const compact = new Intl.NumberFormat('en-IN', { notation: 'compact', maximumFractionDigits: 1 })
const plain = new Intl.NumberFormat('en-IN', { maximumFractionDigits: 3 })

/**
 * One series over time. Point at or tap a column for its value; the same numbers are in the table below it, which is what
 * a screen reader and the keyboard get. `still` leaves the table out, for print.
 */
export function Columns({ columns, format, caption, head, showLabel = () => true, still = false }: {
  columns: Column[]
  format: (value: number) => ReactNode
  caption: string
  head: [string, string]
  showLabel?: (index: number) => boolean
  still?: boolean
}) {
  const [active, setActive] = useState<number | null>(null)
  const scale = ticks(Math.max(...columns.map((c) => c.value)))
  const top = scale[scale.length - 1] || 1
  const tick = (n: number) => (top >= 10_000 ? compact : plain).format(n)
  const shown = active === null ? undefined : columns[active]

  return (
    <figure>
      <div className="relative flex h-48 gap-3" aria-hidden onPointerLeave={() => setActive(null)}>
        <div className="relative w-10 shrink-0 text-right text-xs text-ink-muted tabular-nums">
          {scale.map((n) => (
            <span key={n} className="absolute right-0 translate-y-1/2" style={{ bottom: `${(n / top) * 100}%` }}>
              {tick(n)}
            </span>
          ))}
        </div>
        <div className="relative min-w-0 flex-1">
          {scale.map((n) => (
            <div key={n} className="absolute inset-x-0 border-t border-line" style={{ bottom: `${(n / top) * 100}%` }} />
          ))}
          <div className="absolute inset-0 flex">
            {columns.map((c, i) => (
              <div key={c.label} className="flex h-full min-w-0 flex-1 items-end justify-center px-px" onPointerEnter={() => setActive(i)} onPointerDown={() => setActive(i)}>
                <div
                  className={cn('w-full max-w-6 rounded-t bg-forest print:[print-color-adjust:exact]', active !== null && active !== i && 'opacity-50')}
                  style={{ height: c.value ? `max(${(c.value / top) * 100}%, 2px)` : 0 }}
                />
              </div>
            ))}
          </div>
          {shown && active !== null && (
            <div
              className="pointer-events-none absolute -top-2 z-10 rounded-md border border-line bg-raised px-3 py-2 text-sm whitespace-nowrap shadow-lifted"
              style={active < columns.length / 2 ? { left: `${((active + 1) / columns.length) * 100}%` } : { right: `${(1 - active / columns.length) * 100}%` }}
            >
              <span className="block font-medium text-ink">{format(shown.value)}</span>
              <span className="block text-ink-muted">{shown.label}</span>
            </div>
          )}
        </div>
      </div>
      <div className="mt-2 flex gap-3 text-xs text-ink-muted" aria-hidden>
        <span className="w-10 shrink-0" />
        <div className="flex min-w-0 flex-1">
          {columns.map((c, i) => (
            <span key={c.label} className="flex min-w-0 flex-1 justify-center">
              <span className="whitespace-nowrap">{showLabel(i) ? c.short : ''}</span>
            </span>
          ))}
        </div>
      </div>
      {!still && (
        <details className="mt-3 text-sm">
          <summary className="cursor-pointer text-ink-muted hover:text-ink">Show as a table</summary>
          <table className="mt-2 w-full text-left">
            <caption className="sr-only">{caption}</caption>
            <thead>
              <tr className="border-b border-line text-ink-muted">
                <th scope="col" className="py-1.5 font-medium">{head[0]}</th>
                <th scope="col" className="py-1.5 text-right font-medium">{head[1]}</th>
              </tr>
            </thead>
            <tbody>
              {columns.map((c) => (
                <tr key={c.label} className="border-b border-line">
                  <td className="py-1.5 text-ink">{c.label}</td>
                  <td className="py-1.5 text-right text-ink tabular-nums">{format(c.value)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </details>
      )}
    </figure>
  )
}
