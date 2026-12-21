import { describeMonths, monthNames, useCurrentMonth } from '@/lib/destinations'
import { cn } from '@/lib/utils'

/**
 * Twelve marks, January to December; the recommended months are filled. The current month is
 * underlined so "is now a good time?" can be read at a glance.
 */
export function SeasonStrip({ months, size = 'sm', className }: { months: number[]; size?: 'sm' | 'lg'; className?: string }) {
  const best = new Set(months)
  const now = useCurrentMonth()
  return (
    <div className={cn('flex flex-col gap-1.5', className)}>
      <div role="img" aria-label={`Best months: ${describeMonths(months)}`} className={cn('flex items-end', size === 'lg' ? 'gap-1.5' : 'gap-[3px]')}>
        {monthNames.map((name, i) => {
          const m = i + 1
          return (
            <span key={name} className="flex flex-1 flex-col items-center gap-1">
              <span
                className={cn(
                  'block w-full rounded-[2px]',
                  size === 'lg' ? 'h-7' : 'h-3',
                  best.has(m) ? 'bg-forest' : 'bg-line',
                )}
              />
              {size === 'lg' && (
                <span className={cn('text-xs tabular-nums', m === now ? 'font-semibold text-ink underline decoration-terracotta decoration-2 underline-offset-4' : 'text-ink-faint')}>
                  {name.slice(0, 1)}
                  <span className="sr-only">{name.slice(1)}</span>
                </span>
              )}
            </span>
          )
        })}
      </div>
    </div>
  )
}
