import { Award, Check } from 'lucide-react'
import { Link } from 'react-router'
import { LoadError } from '@/components/destinations/States'
import { Skeleton } from '@/components/ui/skeleton'
import { count, useStatistics, type Achievement } from '@/lib/stats'
import { cn } from '@/lib/utils'

export function AchievementsPage() {
  const stats = useStatistics()
  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Achievements</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">Milestones from your finished trips, places and memories. Only you can see them.</p>
      <div className="mt-8">
        {stats.isPending ? (
          <Skeleton className="h-96 w-full" />
        ) : stats.isError ? (
          <LoadError title="Your achievements couldn’t be loaded" error={stats.error} onRetry={() => stats.refetch()} />
        ) : (
          <Groups all={stats.data.achievements} />
        )}
      </div>
    </div>
  )
}

function Groups({ all }: { all: Achievement[] }) {
  const reached = all.filter((a) => a.reached).length
  return (
    <>
      <p className="text-ink">
        {reached === 0 ? 'None reached yet. Your first finished trip brings the first one.' : `${reached} of ${all.length} reached.`}{' '}
        <Link to="/stats" className="text-forest underline underline-offset-4">
          See your statistics
        </Link>
      </p>
      {[...new Set(all.map((a) => a.group))].map((group) => (
        <section key={group} aria-labelledby={`g-${group}`} className="mt-10">
          <h2 id={`g-${group}`} className="font-display text-display-sm text-ink">
            {group}
          </h2>
          <ul className="mt-4 grid gap-3 sm:grid-cols-2">
            {all.filter((a) => a.group === group).map((a) => (
              <Item key={a.code} achievement={a} />
            ))}
          </ul>
        </section>
      ))}
    </>
  )
}

function Item({ achievement: a }: { achievement: Achievement }) {
  return (
    <li className={cn('flex gap-4 rounded-lg border p-5', a.reached ? 'border-line-strong bg-raised' : 'border-line')}>
      <span className={cn('flex size-10 shrink-0 items-center justify-center rounded-full', a.reached ? 'bg-forest text-on-forest' : 'border border-line-strong text-ink-muted')} aria-hidden>
        <Award className="size-5" />
      </span>
      <div className="min-w-0 flex-1">
        <h3 className="font-medium text-ink">{a.title}</h3>
        <p className="text-sm text-ink-muted">{a.description}</p>
        {a.reached ? (
          <p className="mt-2 flex items-center gap-1.5 text-sm font-medium text-forest">
            <Check className="size-4" aria-hidden /> Reached{a.reachedIn && ` in ${a.reachedIn}`}
          </p>
        ) : (
          <>
            <div className="mt-3 h-1.5 overflow-hidden rounded-full bg-sage-wash" aria-hidden>
              <div className="h-full rounded-full bg-forest" style={{ width: `${(a.value / a.target) * 100}%` }} />
            </div>
            <p className="mt-1.5 text-sm text-ink-muted tabular-nums">
              {count(a.value)} of {count(a.target)}
            </p>
          </>
        )}
      </div>
    </li>
  )
}
