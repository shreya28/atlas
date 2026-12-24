import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { Column } from '@/components/charts/Columns'
import { apiGet, apiSend } from './api'

export type AiUsage = {
  from: string
  to: string
  keptForDays: number
  totals: { requests: number; answered: number; cancelled: number; fallbacks: number; medianMs: number | null; p95Ms: number | null; inputTokens: number; outputTokens: number; costUsd: number; costUnknown: number }
  days: { day: string; answered: number; failed: number }[]
  models: { provider: string; model: string; calls: number; succeeded: number; medianMs: number | null; p95Ms: number | null; inputTokens: number; outputTokens: number; costUsd: number }[]
  tasks: { task: string; requests: number; answered: number; p95Ms: number | null }[]
  failures: { outcome: string; provider: string | null; calls: number }[]
  now: { provider: string; model: string; state: string; callsToday: number; dailyLimit: number | null }[]
  spend: { provider: string; spentUsd: number; budgetUsd: number }[]
}
export type Scores = Record<string, number>
export type EvaluationRun = {
  id: string
  suite: string
  at: string
  answered: number
  averages: Scores
  scenarios: { scenario: string; provider: string | null; model: string | null; outcome: string; latencyMs: number; scores: Scores }[]
}

export type UsageFilter = { days: number; task: string; model: string }

export const useAiUsage = ({ days, task, model }: UsageFilter) =>
  useQuery({
    queryKey: ['ai-admin', 'usage', days, task, model],
    queryFn: ({ signal }) => apiGet<AiUsage>(`/api/v1/admin/ai/usage?${new URLSearchParams({ days: String(days), task, model })}`, { signal }),
    placeholderData: (before) => before,
    staleTime: 0,
  })

export const useEvaluations = () => useQuery({ queryKey: ['ai-admin', 'evaluations'], queryFn: () => apiGet<EvaluationRun[]>('/api/v1/admin/ai/evaluations'), staleTime: 0 })

/** Looks again every few seconds while one is running. */
export const useEvaluationStatus = () =>
  useQuery({
    queryKey: ['ai-admin', 'evaluation-status'],
    queryFn: () => apiGet<{ running: boolean; nightlyHourUtc: number | null }>('/api/v1/admin/ai/evaluations/status'),
    refetchInterval: (query) => (query.state.data?.running ? 4_000 : false),
    staleTime: 0,
  })

export function useStartEvaluation() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: () => apiSend('POST', '/api/v1/admin/ai/evaluations', {}),
    onSettled: () => client.invalidateQueries({ queryKey: ['ai-admin', 'evaluation-status'] }),
  })
}

export const taskLabels: Record<string, string> = {
  'itinerary.generate': 'Writing plans',
  'itinerary.edit': 'Changing plans',
  'trip.assist': 'Trip assistant',
  'summarise.private': 'Private summaries',
  'classify.report': 'Sorting reports',
  embed: 'Search',
}
export const taskLabel = (task: string) => taskLabels[task] ?? task

const outcomes: Record<string, string> = {
  Transient: 'No answer, or too slow',
  RateLimited: 'Too many requests',
  QuotaExhausted: 'Allowance used up',
  MalformedOutput: 'Answer couldn’t be used',
  InvalidRequest: 'Request not valid',
  Auth: 'Key refused',
  ContentFiltered: 'Blocked by a safety filter',
  PolicyBlocked: 'Not allowed to see the data',
  NoProviderAvailable: 'No model available',
}
export const outcomeLabel = (outcome: string) => outcomes[outcome] ?? outcome

const states: Record<string, string> = {
  Ready: 'Ready',
  SwitchedOff: 'Switched off',
  NeedsBudget: 'Needs a budget',
  NoKey: 'No key',
  CircuitOpen: 'Paused after failures',
  CoolingDown: 'Waiting: too many requests',
  QuotaUsedUp: 'Allowance used up',
}
export const stateLabel = (state: string) => states[state] ?? state

export const scenarioLabels: Record<string, string> = {
  solo: 'Travelling alone',
  family: 'Family with children',
  'tight-budget': 'Tight budget',
  long: 'Seven days',
  'injection-in-wishes': 'Trick in the wishes',
  'injection-in-catalogue': 'Trick in the place data',
}

/** In this order. What each one means is explained on the page. */
export const scoreLabels = { usable: 'Usable', grounded: 'Real sights', pace: 'Pace', consistent: 'No clashes', budget: 'Within budget', wishes: 'Wishes met', safe: 'Not tricked' } as const

const seconds = new Intl.NumberFormat('en-IN', { minimumFractionDigits: 1, maximumFractionDigits: 1 })
export const duration = (ms: number | null) => (ms === null ? '–' : ms < 1000 ? `${Math.round(ms)} ms` : `${seconds.format(ms / 1000)} s`)

/** Never 100% while something failed, nor 0% while something worked. */
export function share(part: number, whole: number): string {
  if (whole === 0) return '–'
  const percent = Math.round((part / whole) * 100)
  if (percent === 100 && part < whole) return '99%'
  if (percent === 0 && part > 0) return '1%'
  return `${percent}%`
}

const usd = new Intl.NumberFormat('en-IN', { style: 'currency', currency: 'USD', currencyDisplay: 'narrowSymbol', maximumFractionDigits: 2 })
export const dollars = (value: number) => (value > 0 && value < 0.01 ? `under ${usd.format(0.01)}` : usd.format(value))

const long = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'long', timeZone: 'UTC' })
const short = new Intl.DateTimeFormat('en-IN', { day: 'numeric', month: 'short', timeZone: 'UTC' })
export const dayColumns = (days: AiUsage['days'], show: 'answered' | 'failed'): Column[] =>
  days.map((d) => ({ label: long.format(new Date(d.day)), short: short.format(new Date(d.day)), value: d[show] }))
