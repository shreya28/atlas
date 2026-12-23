import { Luggage, Users } from 'lucide-react'
import { Link } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useInvitations } from '@/lib/group'
import { useTrips } from '@/lib/trips'
import { TripList } from '@/pages/trips/TripsPage'
import { InvitationCard } from './InvitationCard'

export function GroupPage() {
  const invitations = useInvitations()
  const trips = useTrips('upcoming')
  const shared = trips.data?.filter((t) => t.people > 1) ?? []
  const own = trips.data?.filter((t) => t.role === 'Owner' && t.people === 1).slice(0, 3) ?? []

  return (
    <div className="mx-auto max-w-5xl px-5 py-8 sm:px-8 lg:py-12">
      <h1 className="font-display text-display-md text-ink">Group travel</h1>
      <p className="mt-2 max-w-xl text-lg text-ink-muted">Trips you plan with other people. Vote on ideas, talk it over, and see each other’s changes as they happen.</p>

      {invitations.isError ? (
        <LoadError className="mt-8" title="Your invitations couldn’t be loaded" error={invitations.error} onRetry={() => invitations.refetch()} />
      ) : (
        (invitations.data?.length ?? 0) > 0 && (
          <section aria-labelledby="invitations-heading" className="mt-8">
            <h2 id="invitations-heading" className="font-medium text-ink">
              Waiting for your answer
            </h2>
            <ul className="mt-3 space-y-3">
              {invitations.data?.map((i) => (
                <li key={i.id}>
                  <InvitationCard invitation={i} />
                </li>
              ))}
            </ul>
          </section>
        )
      )}

      <section aria-labelledby="shared-heading" className="mt-10">
        <h2 id="shared-heading" className="font-medium text-ink">
          Shared trips
        </h2>
        <div className="mt-3">
          {trips.isPending ? (
            <Skeleton className="h-28 w-full" />
          ) : trips.isError ? (
            <LoadError title="Your trips couldn’t be loaded" error={trips.error} onRetry={() => trips.refetch()} />
          ) : shared.length > 0 ? (
            <TripList trips={shared} label="Shared trips" />
          ) : (
            <EmptyState
              icon={<Users className="size-6 text-forest" aria-hidden />}
              title="No shared trips coming up"
              action={
                own.length === 0 ? (
                  <Button asChild>
                    <Link to="/trips/new">
                      <Luggage aria-hidden /> Plan a trip
                    </Link>
                  </Button>
                ) : (
                  <ul aria-label="Invite people to" className="flex flex-wrap gap-2">
                    {own.map((t) => (
                      <li key={t.id}>
                        <Button asChild variant="secondary" className="h-auto min-h-10 py-2 text-left whitespace-normal">
                          <Link to={`/trips/${t.id}?tab=people`}>
                            <span className="[overflow-wrap:anywhere]">Invite people to {t.title}</span>
                          </Link>
                        </Button>
                      </li>
                    ))}
                  </ul>
                )
              }
            >
              Make a trip, then invite people by email from its People page.
            </EmptyState>
          )}
        </div>
      </section>
    </div>
  )
}
