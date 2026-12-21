import { Link } from 'react-router'
import { Skeleton } from '@/components/ui/skeleton'
import { budgetTiers, describeMonths, formatCoordinates, type DestinationCard } from '@/lib/destinations'
import { cn } from '@/lib/utils'
import { SaveButton } from './SaveButton'
import { SeasonStrip } from './SeasonStrip'

/**
 * A place, set like an entry in a gazetteer: its position on the globe, its name, the months
 * to go and what it costs, relative to the rest of the catalogue.
 */
export function PlaceCard({ place, className, extra }: { place: DestinationCard; className?: string; extra?: React.ReactNode }) {
  return (
    <article
      className={cn(
        'group relative flex flex-col rounded-lg border border-line bg-raised p-5 transition-colors duration-150 hover:border-line-strong',
        className,
      )}
    >
      <div className="flex items-start justify-between gap-3">
        <p className="pt-1.5 text-xs tracking-wide text-ink-faint tabular-nums">{formatCoordinates(place.latitude, place.longitude)}</p>
        <div className="-mt-1.5 -mr-2 flex items-center">
          {extra}
          <SaveButton slug={place.slug} name={place.name} saved={place.isSaved} />
        </div>
      </div>
      <h3 className="mt-1 font-display text-2xl leading-tight text-ink">
        <Link to={`/destinations/${place.slug}`} className="outline-none after:absolute after:inset-0 after:rounded-lg focus-visible:after:outline-2 focus-visible:after:outline-focus">
          {place.name}
        </Link>
      </h3>
      <p className="mt-0.5 text-sm text-ink-muted">
        {place.countryName}
        <span className="text-ink-faint">, {place.kind}</span>
      </p>
      <p className="mt-3 line-clamp-2 text-sm text-ink-muted">{place.summary}</p>
      <div className="mt-auto pt-5">
        <SeasonStrip months={place.bestMonths} />
        <div className="mt-2 flex items-baseline justify-between gap-3 text-xs">
          <span className="truncate text-ink-muted">{describeMonths(place.bestMonths)}</span>
          <span className="shrink-0 font-medium text-ink">{budgetTiers[place.budgetLevel]?.label}</span>
        </div>
      </div>
    </article>
  )
}

export function PlaceCardSkeleton() {
  return (
    <div className="flex flex-col rounded-lg border border-line bg-raised p-5">
      <Skeleton className="h-3 w-28" />
      <Skeleton className="mt-3 h-7 w-2/3" />
      <Skeleton className="mt-2 h-4 w-1/3" />
      <Skeleton className="mt-4 h-4 w-full" />
      <Skeleton className="mt-1.5 h-4 w-4/5" />
      <Skeleton className="mt-6 h-3 w-full" />
    </div>
  )
}

export function PlaceGrid({ children, className }: { children: React.ReactNode; className?: string }) {
  return <div className={cn('grid gap-4 sm:grid-cols-2 xl:grid-cols-3 2xl:grid-cols-4', className)}>{children}</div>
}
