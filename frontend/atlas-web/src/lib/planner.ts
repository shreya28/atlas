import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { apiGet, apiSend } from './api'
import { addDays, daysBetween, type ActivityKind } from './trips'

// ---- Types (mirror the API's contracts) ----

export type PlannerStatus = { hasConsent: boolean; noticeVersion: string; aiRequestsLeft: number; aiRequestsPerDay: number }

export type PlanItem = {
  id: string
  title: string
  kind: ActivityKind
  startTime: string | null
  endTime: string | null
  place: string | null
  estimatedCost: number | null
  notes: string | null
  /** Names a sight in the Atlas catalogue. Anything else is only a suggestion. */
  verified: boolean
}

export type PlanDay = { number: number; date: string; title: string | null; items: PlanItem[] }
export type PlanChange = { type: 'added' | 'removed' | 'changed' | 'moved' | 'retitled'; itemId: string | null; title: string; day: number }
export type PlanMessage = { id: string; fromPerson: boolean; text: string; createdAt: string }
export type PlanSummary = { id: string; place: string; country: string; startDate: string; days: number; usesAi: boolean; saved: boolean; updatedAt: string }

/** What was looked up or checked for the first version by AI. */
export type PlanStep = { name: string; outcome: 'done' | 'skipped' | 'failed' | 'timedOut' | 'refused'; detail: string | null }

export type Plan = {
  id: string
  placeSlug: string
  place: string
  country: string
  startDate: string
  travellers: number
  budget: number | null
  currency: string
  pace: Pace
  interests: string[]
  notes: string | null
  revision: number
  startedAs: 'ai' | 'catalogue'
  usesAi: boolean
  canUndo: boolean
  summary: string
  estimatedTotal: number
  days: PlanDay[]
  changes: PlanChange[]
  messages: PlanMessage[]
  tripId: string | null
  tripIsCurrent: boolean
  steps: PlanStep[]
}

export const paces = { relaxed: 'Relaxed', balanced: 'Balanced', full: 'Full days' } as const
export type Pace = keyof typeof paces

export type PlanOperation = { op: 'add' | 'replace' | 'remove' | 'move' | 'title'; itemId?: string; day?: number; title?: string } & Partial<Omit<PlanItem, 'id' | 'title' | 'verified'>>

export const maxPlanDays = 14
export const maxTravellers = 20

// ---- Queries and changes ----

export const plannerKey = ['planner'] as const
const planKey = (id: string) => [...plannerKey, 'plan', id] as const

export const usePlannerStatus = (enabled = true) =>
  useQuery({ queryKey: [...plannerKey, 'status'], queryFn: () => apiGet<PlannerStatus>('/api/v1/planner/status'), enabled })

export const usePlans = () => useQuery({ queryKey: [...plannerKey, 'plans'], queryFn: () => apiGet<PlanSummary[]>('/api/v1/planner/plans') })

export const usePlan = (id: string) => useQuery({ queryKey: planKey(id), queryFn: () => apiGet<Plan>(`/api/v1/planner/plans/${id}`) })

/** A change that answers with the whole new plan: it is shown at once, and the list and AI allowance are refreshed. */
export function usePlanChange<TVars>(send: (vars: TVars) => Promise<Plan>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: send,
    onSuccess: (plan) => queryClient.setQueryData(planKey(plan.id), plan),
    onSettled: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: [...plannerKey, 'plans'] }),
        queryClient.invalidateQueries({ queryKey: [...plannerKey, 'status'] }),
      ]),
  })
}

export const planUrl = (plan: Pick<Plan, 'id'>, path = '') => `/api/v1/planner/plans/${plan.id}${path}`

export const useEditPlan = (plan: Plan) =>
  usePlanChange((operation: PlanOperation) => apiSend<Plan>('POST', planUrl(plan, '/edits'), { revision: plan.revision, operation }))

// ---- Words ----

/** "Added Tea stop to day 2" for each difference from the revision before. */
export function describeChange(c: PlanChange): string {
  switch (c.type) {
    case 'added':
      return `Added ${c.title} to day ${c.day}`
    case 'removed':
      return `Removed ${c.title} from day ${c.day}`
    case 'moved':
      return `Moved ${c.title} to day ${c.day}`
    case 'changed':
      return `Changed ${c.title} on day ${c.day}`
    case 'retitled':
      return c.title ? `Renamed day ${c.day} to ${c.title}` : `Removed the name of day ${c.day}`
  }
}

/** How a plan by AI was made, in words. Steps from a newer API that this page doesn't know are left out. */
export function describeStep({ name, outcome, detail }: PlanStep): string | null {
  const done = outcome === 'done'
  const n = Number(detail)
  switch (name) {
    case 'weather':
      if (done) return `Used the forecast for ${n} ${n === 1 ? 'day' : 'days'} of the trip (weather data by Open-Meteo.com)`
      return outcome === 'skipped' ? 'No forecast yet: the trip is too far ahead' : 'Couldn’t get a forecast, so the weather isn’t considered'
    case 'sights':
      return done ? `Grouped ${n} ${n === 1 ? 'sight' : 'sights'} from our catalogue by area` : 'No sights in our catalogue to start from'
    case 'budget':
      return done ? 'Worked out your budget for each day' : null
    case 'draft':
      return done ? 'AI wrote a draft' : null
    case 'check':
      return n === 0 ? 'Checked costs, times and repeated visits: nothing to correct' : `Checked costs, times and repeated visits: ${n} ${n === 1 ? 'problem' : 'problems'}`
    case 'repair':
      if (!done) return 'AI couldn’t correct that, so look at it yourself'
      return n === 0 ? 'AI corrected it' : `AI corrected some of it: ${n} left`
    default:
      return null
  }
}

/** Last day of a plan of `days` days. */
export const planEnd = (start: string, days: number) => addDays(start, days - 1)

/** How long the dates make the plan, or what is wrong with them. */
export function planLength(start: string, end: string): { days: number; error?: string } {
  if (!start || !end) return { days: 0, error: 'Choose both dates.' }
  const days = daysBetween(start, end) + 1
  if (days < 1) return { days, error: 'The trip ends before it starts.' }
  if (days > maxPlanDays) return { days, error: `The planner makes plans of up to ${maxPlanDays} days.` }
  return { days }
}
