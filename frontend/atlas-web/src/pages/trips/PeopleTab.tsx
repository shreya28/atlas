import { useMutation, useQueryClient } from '@tanstack/react-query'
import { LoaderCircle, Mail, UserPlus } from 'lucide-react'
import { useState } from 'react'
import { useNavigate } from 'react-router'
import { Avatar } from '@/components/account/Avatar'
import { LoadError } from '@/components/destinations/States'
import { FormMessage, SelectField, TextField } from '@/components/forms/fields'
import { Modal, ModalActions, ModalError } from '@/components/trips/Modal'
import { Button } from '@/components/ui/button'
import { Skeleton } from '@/components/ui/skeleton'
import { fieldErrors } from '@/lib/api'
import { roleText, usePeople, type Member, type SentInvitation } from '@/lib/group'
import { forgetTrip, formatDate, tripApi, tripsKey, useTripMutation, type TripDetail, type TripRole } from '@/lib/trips'

export default function PeopleTab({ trip }: { trip: TripDetail }) {
  const people = usePeople(trip.id)
  const isOwner = trip.role === 'Owner'

  return (
    <div className="max-w-3xl">
      <h2 className="font-display text-display-sm text-ink">People</h2>
      <p className="mt-2 max-w-2xl text-ink-muted">
        Everyone here sees the plan, bookings, packing list, expenses, ideas and chat. Reminders, and files you haven’t shared, stay your own.
      </p>
      {isOwner && <InviteForm tripId={trip.id} />}
      <div className="mt-8">
        {people.isPending ? (
          <Skeleton className="h-32 w-full" />
        ) : people.isError ? (
          <LoadError title="The people couldn’t be loaded" error={people.error} onRetry={() => people.refetch()} />
        ) : (
          <>
            <ul aria-label="People on this trip" className="divide-y divide-line rounded-lg border border-line bg-raised">
              {people.data.members.map((m) => (
                <MemberRow key={m.userId} trip={trip} member={m} />
              ))}
            </ul>
            {people.data.invitations.length > 0 && (
              <>
                <h3 className="mt-8 font-medium text-ink">Invitations</h3>
                <ul aria-label="Invitations sent" className="mt-3 divide-y divide-line rounded-lg border border-line bg-raised">
                  {people.data.invitations.map((i) => (
                    <InvitationRow key={i.id} tripId={trip.id} invitation={i} />
                  ))}
                </ul>
              </>
            )}
          </>
        )}
      </div>
    </div>
  )
}

function RoleOptions() {
  return (
    <>
      <option value="Editor">{roleText.Editor}</option>
      <option value="Viewer">{roleText.Viewer}</option>
    </>
  )
}

function InviteForm({ tripId }: { tripId: string }) {
  const [email, setEmail] = useState('')
  const [role, setRole] = useState<TripRole>('Editor')
  const [sentTo, setSentTo] = useState<string | null>(null)
  const invite = useTripMutation(() => tripApi(tripId).send('POST', '/invitations', { email: email.trim(), role }))
  const errors = invite.isError ? fieldErrors(invite.error) : {}

  return (
    <form
      className="mt-6 rounded-lg border border-line bg-raised p-5"
      noValidate
      onSubmit={(e) => {
        e.preventDefault()
        setSentTo(null)
        invite.mutate(undefined, {
          onSuccess: () => {
            setSentTo(email.trim())
            setEmail('')
          },
        })
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <TextField label="Invite by email" type="email" autoComplete="off" value={email} onChange={(e) => setEmail(e.target.value)} maxLength={254} placeholder="name@example.com" error={errors.email} />
        <SelectField label="What they can do" value={role} onChange={(e) => setRole(e.target.value as TripRole)} error={errors.role}>
          <RoleOptions />
        </SelectField>
      </div>
      <p className="mt-3 text-sm text-ink-muted">We email them your name, the trip’s name and its start date. They need an Atlas account with that address to join.</p>
      {invite.isError && Object.keys(errors).length === 0 && (
        <div className="mt-4">
          <FormMessage tone="error">{invite.error.message}</FormMessage>
        </div>
      )}
      {sentTo && !invite.isPending && (
        <p role="status" className="mt-4 text-sm text-forest [overflow-wrap:anywhere]">
          Invitation sent to {sentTo}.
        </p>
      )}
      <Button type="submit" className="mt-4" disabled={!email.trim() || invite.isPending}>
        {invite.isPending ? <LoaderCircle className="animate-spin" aria-hidden /> : <UserPlus aria-hidden />} Send invitation
      </Button>
    </form>
  )
}

function MemberRow({ trip, member }: { trip: TripDetail; member: Member }) {
  const change = useTripMutation((role: string) => tripApi(trip.id).send('PUT', `/members/${member.userId}`, { role }))
  const isOwner = trip.role === 'Owner'
  const canRemove = member.role !== 'Owner' && (isOwner || member.isYou)

  return (
    <li className="px-5 py-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="flex min-w-0 items-center gap-3">
          <Avatar name={member.name} src={null} className="size-9 text-sm" />
          <div className="min-w-0">
            <p className="font-medium text-ink [overflow-wrap:anywhere]">
              {member.name} {member.isYou && <span className="font-normal text-ink-muted">(you)</span>}
            </p>
            {!(isOwner && member.role !== 'Owner') && <p className="text-sm text-ink-muted">{roleText[member.role]}</p>}
          </div>
        </div>
        <div className="flex items-center gap-2">
          {isOwner && member.role !== 'Owner' && (
            <select
              aria-label={`What ${member.name} can do`}
              value={member.role}
              disabled={change.isPending}
              onChange={(e) => change.mutate(e.target.value)}
              className="h-9 rounded-md border border-line-strong bg-raised px-2 text-sm text-ink"
            >
              <RoleOptions />
            </select>
          )}
          {canRemove && <RemoveDialog trip={trip} member={member} />}
        </div>
      </div>
      {change.isError && (
        <div className="mt-3">
          <FormMessage tone="error">{change.error.message}</FormMessage>
        </div>
      )}
    </li>
  )
}

function RemoveDialog({ trip, member }: { trip: TripDetail; member: Member }) {
  const queryClient = useQueryClient()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  const remove = useMutation({
    mutationFn: () => tripApi(trip.id).send('DELETE', `/members/${member.userId}`),
    onSuccess: async () => {
      if (!member.isYou) {
        setOpen(false)
        await queryClient.invalidateQueries({ queryKey: tripsKey })
        return
      }
      navigate('/trips', { replace: true })
      await forgetTrip(queryClient, trip.id)
    },
  })

  return (
    <Modal
      open={open}
      onOpenChange={(o) => {
        setOpen(o)
        remove.reset()
      }}
      trigger={
        <Button variant="ghost" size="sm" aria-label={member.isYou ? 'Leave this trip' : `Remove ${member.name}`}>
          {member.isYou ? 'Leave' : 'Remove'}
        </Button>
      }
      title={member.isYou ? `Leave “${trip.title}”?` : `Remove ${member.name}?`}
      description={
        member.isYou
          ? 'You lose access straight away. The files you added to this trip and your reminders are deleted. Your messages and ideas stay, and so do shared expenses, with what you owe or get back.'
          : 'They lose access straight away. The files they added to this trip, shared ones too, are deleted. Their messages and ideas stay, and so do shared expenses, with what they owe or get back.'
      }
    >
      <form
        className="mt-6"
        onSubmit={(e) => {
          e.preventDefault()
          remove.mutate()
        }}
      >
        <ModalError error={remove.error} show />
        <ModalActions busy={remove.isPending} submitLabel={member.isYou ? 'Leave trip' : 'Remove'} danger />
      </form>
    </Modal>
  )
}

function InvitationRow({ tripId, invitation: i }: { tripId: string; invitation: SentInvitation }) {
  const revoke = useTripMutation(() => tripApi(tripId).send('DELETE', `/invitations/${i.id}`))
  const state = i.status === 'Pending' ? `Waiting for an answer until ${formatDate(i.expiresAt)}` : i.status === 'Expired' ? 'No answer in time. You can invite them again.' : 'Declined'
  return (
    <li className="flex flex-wrap items-center justify-between gap-3 px-5 py-3">
      <div className="flex min-w-0 items-center gap-3">
        <Mail className="size-5 shrink-0 text-ink-muted" aria-hidden />
        <div className="min-w-0">
          <p className="font-medium text-ink [overflow-wrap:anywhere]">{i.email}</p>
          <p className="text-sm text-ink-muted">
            {state}
            {i.status === 'Pending' && `. ${roleText[i.role]}.`}
          </p>
          {revoke.isError && <p className="text-sm text-danger">{revoke.error.message}</p>}
        </div>
      </div>
      {i.status === 'Pending' && (
        <Button variant="ghost" size="sm" aria-label={`Withdraw the invitation to ${i.email}`} disabled={revoke.isPending} onClick={() => revoke.mutate(undefined)}>
          Withdraw
        </Button>
      )}
    </li>
  )
}
