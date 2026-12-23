import { LoaderCircle } from 'lucide-react'
import { useNavigate } from 'react-router'
import { FormMessage } from '@/components/forms/fields'
import { Button } from '@/components/ui/button'
import { useAnswerInvitation, type ReceivedInvitation } from '@/lib/group'
import { formatDate, formatDateRange } from '@/lib/trips'

export function InvitationCard({ invitation: i, level = 'h3' }: { invitation: ReceivedInvitation; level?: 'h1' | 'h3' }) {
  const navigate = useNavigate()
  const answer = useAnswerInvitation((tripId) => navigate(`/trips/${tripId}`))
  const Heading = level
  const busy = (accept: boolean) => answer.isPending && answer.variables.accept === accept

  return (
    <article className="rounded-lg border border-line bg-raised p-6">
      <p className="text-ink-muted">{i.invitedBy} invited you to</p>
      <Heading className="mt-1 font-display text-display-sm text-ink [overflow-wrap:anywhere]">{i.tripTitle}</Heading>
      <p className="mt-2 text-ink">{formatDateRange(i.startDate, i.endDate)}</p>
      <p className="mt-2 max-w-xl text-sm text-ink-muted">
        {i.role === 'Editor' ? 'You’ll be able to see and change the plan.' : 'You’ll be able to see the plan, suggest ideas, vote and chat.'} The others will see your name. Open until {formatDate(i.expiresAt)}.
      </p>
      {answer.isError && (
        <div className="mt-4">
          <FormMessage tone="error">{answer.error.message}</FormMessage>
        </div>
      )}
      <div className="mt-5 flex gap-2">
        <Button disabled={answer.isPending} onClick={() => answer.mutate({ id: i.id, accept: true })}>
          {busy(true) && <LoaderCircle className="animate-spin" aria-hidden />} Join the trip
        </Button>
        <Button variant="secondary" disabled={answer.isPending} onClick={() => answer.mutate({ id: i.id, accept: false })}>
          {busy(false) && <LoaderCircle className="animate-spin" aria-hidden />} Decline
        </Button>
      </div>
    </article>
  )
}
