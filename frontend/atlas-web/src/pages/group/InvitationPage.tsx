import { Link, useParams } from 'react-router'
import { EmptyState, LoadError } from '@/components/destinations/States'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { useInvitations } from '@/lib/group'
import { useSession } from '@/lib/session'
import { InvitationCard } from './InvitationCard'

/** Where the link in the invitation email leads. */
export function InvitationPage() {
  const { id } = useParams()
  const invitations = useInvitations()
  const email = useSession().data?.user?.email
  const invitation = invitations.data?.find((i) => i.id === id)

  return (
    <div className="mx-auto max-w-2xl px-5 py-10 sm:px-8 lg:py-16">
      {invitations.isPending ? (
        <Skeleton className="h-56 w-full" />
      ) : invitations.isError ? (
        <LoadError title="The invitation couldn’t be loaded" error={invitations.error} onRetry={() => invitations.refetch()} />
      ) : invitation ? (
        <InvitationCard invitation={invitation} level="h1" />
      ) : (
        <>
          <h1 className="sr-only">Invitation</h1>
          <EmptyState
            title="This invitation isn’t open"
            action={
              <Button asChild>
                <Link to="/group">Go to group travel</Link>
              </Button>
            }
          >
            It may have been answered, withdrawn or run out, or been sent to a different email address. You’re signed in as{' '}
            <span className="font-medium text-ink [overflow-wrap:anywhere]">{email}</span>.
          </EmptyState>
        </>
      )}
    </div>
  )
}
