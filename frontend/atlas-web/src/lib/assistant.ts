import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiGet, apiSend } from './api'
import { plannerKey } from './planner'
import { activityKinds, formatDayHeading, formatMoney, shortTime, tripsKey, type ActivityKind } from './trips'

/** An item as it is, or as it would be. */
export type ItemPlan = { date: string; title: string; kind: ActivityKind; startTime: string | null; endTime: string | null; place: string | null; estimatedCost: number | null }

/** A change the assistant suggests. Without `before` it adds an item, without `after` it removes one. */
export type Suggestion = { id: string; before: ItemPlan | null; after: ItemPlan | null; status: 'pending' | 'applied' | 'dismissed' | 'failed' }

export type AssistantMessage = { id: string; fromPerson: boolean; text: string; createdAt: string; sources: string[]; proposals: Suggestion[] }

export type Conversation = { canAsk: boolean; messages: AssistantMessage[] }

const key = (tripId: string) => ['assistant', tripId] as const
const url = (tripId: string, path = '') => `/api/v1/planner/trips/${tripId}/assistant${path}`

export const useAssistant = (tripId: string) => useQuery({ queryKey: key(tripId), queryFn: () => apiGet<Conversation>(url(tripId)) })

/** Asks a question. With `accept`, the AI notice with that version is accepted first. */
export function useAsk(tripId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ text, accept }: { text: string; accept?: string }) => {
      if (accept) await apiSend('PUT', '/api/v1/planner/consent', { isAdult: true, noticeVersion: accept })
      return apiSend<Conversation>('POST', url(tripId), { text })
    },
    onSuccess: (conversation) => queryClient.setQueryData(key(tripId), conversation),
    onSettled: () => queryClient.invalidateQueries({ queryKey: [...plannerKey, 'status'] }),
  })
}

export function useDecide(tripId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, confirm }: { id: string; confirm: boolean }) => apiSend<Conversation>('POST', url(tripId, `/suggestions/${id}/${confirm ? 'confirm' : 'dismiss'}`)),
    onSuccess: (conversation) => queryClient.setQueryData(key(tripId), conversation),
    // After a refusal too: it means that the trip or the suggestion is no longer what this page shows.
    onSettled: (_, error, { confirm }) =>
      Promise.all([confirm && queryClient.invalidateQueries({ queryKey: tripsKey }), error && queryClient.invalidateQueries({ queryKey: key(tripId) })]),
  })
}

export function useClearConversation(tripId: string) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => apiSend('DELETE', url(tripId)),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: key(tripId) }),
  })
}

// ---- Words ----

const times = (p: ItemPlan) => (p.startTime ? [shortTime(p.startTime), p.endTime && shortTime(p.endTime)].filter(Boolean).join('–') : 'no time')
const cost = (p: ItemPlan, currency: string) => (p.estimatedCost == null ? 'no estimate' : p.estimatedCost === 0 ? 'free' : `about ${formatMoney(p.estimatedCost, currency)}`)

export const suggestionTitle = ({ before, after }: Suggestion) => (before ? (after ? `Change ${before.title}` : `Remove ${before.title}`) : `Add ${after?.title ?? ''}`)

/** Everything a confirmation will do, so that nobody agrees to something they weren't shown. */
export function suggestionDetails({ before, after }: Suggestion, currency: string): string[] {
  const whole = (p: ItemPlan) =>
    [formatDayHeading(p.date), p.startTime && times(p), activityKinds[p.kind], p.place, p.estimatedCost != null && capital(cost(p, currency))].filter((x): x is string => !!x)
  if (!before || !after) return whole((after ?? before)!)
  const fields: [string, string, string][] = [
    ['Name', before.title, after.title],
    ['Day', formatDayHeading(before.date), formatDayHeading(after.date)],
    ['Time', times(before), times(after)],
    ['Kind', activityKinds[before.kind], activityKinds[after.kind]],
    ['Place', before.place ?? 'none', after.place ?? 'none'],
    ['Cost', cost(before, currency), cost(after, currency)],
  ]
  return fields.filter(([, was, is]) => was !== is).map(([name, was, is]) => `${name}: ${is} (now ${was})`)
}

const capital = (s: string) => s.charAt(0).toUpperCase() + s.slice(1)
