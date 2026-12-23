import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiGet, apiSend } from './api'
import { tripsKey, type ActivityKind, type TripRole } from './trips'

// ---- Types (mirror the API's contracts) ----

export type Member = { userId: string; name: string; role: TripRole; joinedAt: string; isYou: boolean }
export type SentInvitation = { id: string; email: string; role: TripRole; status: 'Pending' | 'Expired' | 'Declined'; expiresAt: string }
export type People = { members: Member[]; invitations: SentInvitation[] }

export type ReceivedInvitation = { id: string; tripTitle: string; startDate: string; endDate: string; invitedBy: string; role: TripRole; expiresAt: string }

export type Idea = {
  id: string
  title: string
  kind: ActivityKind
  place: string | null
  notes: string | null
  suggestedBy: string
  isMine: boolean
  for: number
  against: number
  myVote: -1 | 0 | 1
  plannedOn: string | null
  createdAt: string
}

export type Message = { id: string; author: string; isMine: boolean; text: string; createdAt: string }
export type MessagePage = { messages: Message[]; hasEarlier: boolean }

export type Notification = { id: string; kind: string; text: string; link: string | null; createdAt: string; isRead: boolean }
export type NotificationList = { items: Notification[]; unread: number }

export const roleText: Record<TripRole, string> = {
  Owner: 'Owner',
  Editor: 'Can edit',
  Viewer: 'Can view, suggest and chat',
}

// ---- Queries ----

export const invitationsKey = ['invitations'] as const
export const notificationsKey = ['notifications'] as const

export function usePeople(tripId: string) {
  return useQuery({ queryKey: [...tripsKey, 'people', tripId], queryFn: () => apiGet<People>(`/api/v1/trips/${tripId}/members`) })
}

export function useIdeas(tripId: string) {
  return useQuery({ queryKey: [...tripsKey, 'ideas', tripId], queryFn: () => apiGet<Idea[]>(`/api/v1/trips/${tripId}/ideas`) })
}

/** Newest page first in `pages`; each page reads oldest to newest. */
export function useMessages(tripId: string) {
  return useInfiniteQuery({
    queryKey: [...tripsKey, 'messages', tripId],
    queryFn: ({ pageParam }) => apiGet<MessagePage>(`/api/v1/trips/${tripId}/messages${pageParam ? `?before=${pageParam}` : ''}`),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => (last.hasEarlier ? last.messages[0]?.id : undefined),
  })
}

export function useInvitations(enabled = true) {
  return useQuery({ queryKey: invitationsKey, queryFn: () => apiGet<ReceivedInvitation[]>('/api/v1/trips/invitations'), enabled })
}

/** `onJoined` belongs to the mutation, not to one call: the card that asked is gone by the time the answer is in. */
export function useAnswerInvitation(onJoined: (tripId: string) => void) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, accept }: { id: string; accept: boolean }) =>
      apiSend<{ id: string } | undefined>('POST', `/api/v1/trips/invitations/${id}/${accept ? 'accept' : 'decline'}`),
    onSuccess: (trip, { accept }) => {
      if (accept && trip) onJoined(trip.id)
    },
    onSettled: () => Promise.all([queryClient.invalidateQueries({ queryKey: invitationsKey }), queryClient.invalidateQueries({ queryKey: tripsKey })]),
  })
}

export function useNotifications(enabled: boolean) {
  return useQuery({ queryKey: notificationsKey, queryFn: () => apiGet<NotificationList>('/api/v1/notifications'), enabled })
}

export function useMarkRead() {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (upTo: string) => apiSend('POST', '/api/v1/notifications/read', { upTo }),
    onSettled: () => queryClient.invalidateQueries({ queryKey: notificationsKey }),
  })
}

// ---- Words ----

/** The names of everyone present except you, or null when you are alone. */
export function otherNames(members: readonly Member[], present: readonly string[]): string | null {
  const names = members.filter((m) => !m.isYou && present.includes(m.userId)).map((m) => m.name)
  return names.length ? new Intl.ListFormat('en-IN').format(names) : null
}

/** "14:05" today, "5 Jan, 14:05" before that, in the person's own time zone. */
export function formatMoment(iso: string, now: Date = new Date()): string {
  const at = new Date(iso)
  const time = at.toLocaleTimeString('en-IN', { hour: '2-digit', minute: '2-digit', hour12: false })
  if (at.toDateString() === now.toDateString()) return time
  const sameYear = at.getFullYear() === now.getFullYear()
  return `${at.toLocaleDateString('en-IN', { day: 'numeric', month: 'short', ...(sameYear ? {} : { year: 'numeric' }) })}, ${time}`
}
