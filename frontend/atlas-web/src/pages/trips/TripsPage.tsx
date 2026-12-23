import { CalendarDays, Luggage, MapPin, Plus, Users } from 'lucide-react'
import { Link, useSearchParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { formatDateRange, localToday, useTrips, whenLine, type TripSummary } from '@/lib/trips'
import { cn } from '@/lib/utils'

const tabs = [
  { key: 'upcoming', label: 'Upcoming' },
  { key: 'past', label: 'Past' },
] as const

export function TripsPage() {
  const [params, setParams] = useSearchParams()
  const when = params.get('when') === 'past' ? 'past' : 'upcoming'
  const trips = useTrips(when)

  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <header className="flex flex-col gap-4 sm:flex-row sm:items-end sm:justify-between">
        <div>
          <h1 className="font-display text-display-md text-ink">My trips</h1>
          <p className="mt-2 max-w-xl text-lg text-ink-muted">Every trip, day by day, with its bookings, papers and packing list. Only you and the people you invite can see them.</p>
        </div>
        <Button asChild>
          <Link to="/trips/new">
            <Plus aria-hidden /> New trip
          </Link>
        </Button>
      </header>

      <nav aria-label="Which trips" className="mt-8 flex gap-1 border-b border-line">
        {tabs.map((t) => (
          <Link
            key={t.key}
            to={t.key === 'upcoming' ? '/trips' : '/trips?when=past'}
            aria-current={when === t.key ? 'page' : undefined}
            onClick={(e) => {
              e.preventDefault()
              setParams(t.key === 'upcoming' ? {} : { when: t.key })
            }}
            className={cn(
              '-mb-px border-b-2 px-4 py-2.5 text-sm font-medium transition-colors',
              when === t.key ? 'border-forest text-ink' : 'border-transparent text-ink-muted hover:text-ink',
            )}
          >
            {t.label}
          </Link>
        ))}
      </nav>

      <div className="mt-6">
        {trips.isPending ? (
          <ul aria-label="Loading trips" className="space-y-3" data-testid="trips-loading">
            {[0, 1, 2].map((i) => (
              <li key={i}>
                <Skeleton className="h-28 w-full" />
              </li>
            ))}
          </ul>
        ) : trips.isError ? (
          <LoadError title="Your trips couldn’t be loaded" error={trips.error} onRetry={() => trips.refetch()} />
        ) : trips.data.length === 0 ? (
          when === 'upcoming' ? (
            <EmptyState
              icon={<Luggage className="size-6 text-forest" aria-hidden />}
              title="No trips coming up"
              action={
                <Button asChild>
                  <Link to="/trips/new">
                    <Plus aria-hidden /> Plan a trip
                  </Link>
                </Button>
              }
            >
              Start with a name and dates. Add places, a day-by-day plan, bookings and a packing list as you go.
            </EmptyState>
          ) : (
            <EmptyState title="No past trips yet">Trips move here the day after they end.</EmptyState>
          )
        ) : (
          <TripList trips={trips.data} label={when === 'upcoming' ? 'Upcoming trips' : 'Past trips'} />
        )}
      </div>
    </div>
  )
}

export function TripList({ trips, label }: { trips: TripSummary[]; label: string }) {
  const today = localToday()
  return (
    <ul aria-label={label} className="space-y-3">
      {trips.map((t) => (
        <li key={t.id}>
          <article className="group relative flex flex-col gap-3 rounded-lg border border-line bg-raised p-5 transition-colors hover:border-line-strong sm:flex-row sm:items-center sm:justify-between">
            <div className="min-w-0">
              <h2 className="font-display text-display-sm text-ink [overflow-wrap:anywhere]">
                <Link to={`/trips/${t.id}`} className="after:absolute after:inset-0 after:rounded-lg focus-visible:outline-none">
                  {t.title}
                </Link>
              </h2>
              <p className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-sm text-ink-muted">
                <span className="inline-flex items-center gap-1.5">
                  <CalendarDays className="size-4" aria-hidden />
                  {formatDateRange(t.startDate, t.endDate)}
                </span>
                {t.people > 1 && (
                  <span className="inline-flex items-center gap-1.5">
                    <Users className="size-4" aria-hidden />
                    {t.people} people
                  </span>
                )}
                {t.places.length > 0 && (
                  <span className="inline-flex min-w-0 items-center gap-1.5">
                    <MapPin className="size-4 shrink-0" aria-hidden />
                    <span className="truncate">{t.places.join(', ')}</span>
                  </span>
                )}
              </p>
            </div>
            <div className="flex shrink-0 items-center gap-3 text-sm">
              <span className={cn('font-medium', t.phase === 'ongoing' && t.status !== 'Cancelled' ? 'text-forest' : 'text-ink')}>{whenLine(t, today)}</span>
              <StatusBadge status={t.status} />
              <span className="text-ink-faint">
                {t.activityCount} {t.activityCount === 1 ? 'plan' : 'plans'}
              </span>
            </div>
          </article>
        </li>
      ))}
    </ul>
  )
}

export function StatusBadge({ status }: { status: TripSummary['status'] }) {
  const label = status === 'Planning' ? 'Planning' : status === 'Booked' ? 'Booked' : 'Cancelled'
  return (
    <span
      className={cn(
        'rounded-full border px-2.5 py-0.5 text-xs font-medium',
        status === 'Booked' && 'border-forest/30 bg-sage-wash text-forest',
        status === 'Planning' && 'border-line-strong text-ink-muted',
        status === 'Cancelled' && 'border-danger/30 text-danger',
      )}
    >
      {label}
    </span>
  )
}
