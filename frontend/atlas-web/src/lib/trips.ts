import { useMutation, useQuery, useQueryClient, type QueryClient } from '@tanstack/react-query'
import { apiGet, apiSend, type SendMethod } from './api'

// ---- Types (mirror the API's contracts) ----

export type TripStatus = 'Planning' | 'Booked' | 'Cancelled'
export type TripPhase = 'upcoming' | 'ongoing' | 'past'
export type TripRole = 'Owner' | 'Editor' | 'Viewer'

export type TripSummary = {
  id: string
  title: string
  startDate: string
  endDate: string
  status: TripStatus
  phase: TripPhase
  dayCount: number
  places: string[]
  activityCount: number
  role: TripRole
  people: number
}

export type TripStop = { id: string; slug: string | null; name: string; country: string | null; latitude: number | null; longitude: number | null; arriveOn: string | null; departOn: string | null }

export const activityKinds = {
  sight: 'Sightseeing',
  food: 'Food and drink',
  experience: 'Experience',
  travel: 'Getting around',
  rest: 'Rest',
  other: 'Other',
} as const
export type ActivityKind = keyof typeof activityKinds

export type Activity = {
  id: string
  title: string
  kind: ActivityKind
  startTime: string | null
  endTime: string | null
  place: string | null
  estimatedCost: number | null
  bookingReference: string | null
  notes: string | null
  version: number
}

export type TripDay = { id: string; date: string; number: number; title: string | null; notes: string | null; version: number; activities: Activity[] }

export type Stay = { id: string; name: string; address: string | null; checkIn: string; checkOut: string; nights: number; bookingReference: string | null; notes: string | null; version: number }

export const transportModes = { flight: 'Flight', train: 'Train', bus: 'Bus', car: 'Car', ferry: 'Ferry', other: 'Other' } as const
export type TransportMode = keyof typeof transportModes

export type TransportLeg = {
  id: string
  mode: TransportMode
  fromPlace: string
  toPlace: string
  departLocal: string
  arriveLocal: string | null
  carrier: string | null
  bookingReference: string | null
  notes: string | null
  version: number
}

export type TripDetail = {
  id: string
  title: string
  startDate: string
  endDate: string
  timeZone: string
  currency: string
  status: TripStatus
  phase: TripPhase
  notes: string | null
  version: number
  role: TripRole
  estimatedTotal: number
  stops: TripStop[]
  days: TripDay[]
  stays: Stay[]
  transport: TransportLeg[]
  counts: { documents: number; packingItems: number; packed: number; reminders: number }
  people: number
}

export const documentKinds = { ticket: 'Ticket', booking: 'Booking', insurance: 'Insurance', visa: 'Visa', identity: 'ID copy', other: 'Other' } as const
export type DocumentKind = keyof typeof documentKinds
export type TripDocument = { id: string; fileName: string; contentType: string; sizeBytes: number; kind: DocumentKind; createdAt: string; isShared: boolean; isMine: boolean; addedBy: string }
export type DocumentList = { documents: TripDocument[]; usedBytes: number; quotaBytes: number }

export type PackingItem = { id: string; text: string; category: string; isPacked: boolean }
export type Reminder = { id: string; remindAt: string; text: string; sentAt: string | null }

export const maxDocumentBytes = 10 * 1024 * 1024
export const maxTripDays = 90

// ---- Queries ----

export const tripsKey = ['trips'] as const

export function useTrips(when: 'upcoming' | 'past') {
  return useQuery({ queryKey: [...tripsKey, 'list', when], queryFn: () => apiGet<TripSummary[]>(`/api/v1/trips?when=${when}`) })
}

export function useTrip(id: string) {
  return useQuery({ queryKey: [...tripsKey, 'detail', id], queryFn: () => apiGet<TripDetail>(`/api/v1/trips/${id}`) })
}

export function useTripDocuments(id: string) {
  return useQuery({ queryKey: [...tripsKey, 'documents', id], queryFn: () => apiGet<DocumentList>(`/api/v1/trips/${id}/documents`) })
}

export function usePacking(id: string) {
  return useQuery({ queryKey: [...tripsKey, 'packing', id], queryFn: () => apiGet<PackingItem[]>(`/api/v1/trips/${id}/packing`) })
}

export function useReminders(id: string) {
  return useQuery({ queryKey: [...tripsKey, 'reminders', id], queryFn: () => apiGet<Reminder[]>(`/api/v1/trips/${id}/reminders`) })
}

/**
 * For a trip that was just deleted or left. Its page is still on screen while it animates away, so its data is only
 * marked stale: removing it would make that page ask for it again and get a 404.
 */
export async function forgetTrip(queryClient: QueryClient, tripId: string) {
  await queryClient.invalidateQueries({ predicate: (q) => q.queryKey[0] === tripsKey[0] && q.queryKey[2] === tripId, refetchType: 'none' })
  await queryClient.invalidateQueries({ queryKey: [...tripsKey, 'list'] })
  await queryClient.invalidateQueries({ queryKey: [...tripsKey, 'ledgers'] })
  await queryClient.invalidateQueries({ queryKey: ['memories'] })
}

/** A change to a trip: afterwards every view of trips is refreshed, so counts and versions stay true. */
export function useTripMutation<TVars, TResult = void>(fn: (vars: TVars) => Promise<TResult>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSettled: () => queryClient.invalidateQueries({ queryKey: tripsKey }),
  })
}

export const tripApi = (tripId: string) => ({
  send: <T = void>(method: SendMethod, path: string, body?: unknown) => apiSend<T>(method, `/api/v1/trips/${tripId}${path}`, body),
})

// ---- Dates (calendar dates are plain YYYY-MM-DD: no time zone ever applies to them) ----

const parse = (iso: string) => new Date(`${iso.slice(0, 10)}T00:00:00Z`)

export function addDays(iso: string, days: number): string {
  const d = parse(iso)
  d.setUTCDate(d.getUTCDate() + days)
  return d.toISOString().slice(0, 10)
}

export function daysBetween(from: string, to: string): number {
  return Math.round((parse(to).getTime() - parse(from).getTime()) / 86_400_000)
}

/** Today's date where the person is (their device's calendar). */
export function localToday(now: Date = new Date()): string {
  const y = now.getFullYear()
  const m = String(now.getMonth() + 1).padStart(2, '0')
  const d = String(now.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

const fmt = (options: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat('en-IN', { timeZone: 'UTC', ...options })
const dayMonth = fmt({ day: 'numeric', month: 'short' })
const dayMonthYear = fmt({ day: 'numeric', month: 'short', year: 'numeric' })
const weekdayDayMonth = fmt({ weekday: 'short', day: 'numeric', month: 'short' })
const longDate = fmt({ weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })

export const formatDate = (iso: string) => dayMonthYear.format(parse(iso))
export const formatDayHeading = (iso: string) => weekdayDayMonth.format(parse(iso))
export const formatLongDate = (iso: string) => longDate.format(parse(iso))

/** "5 – 9 Jan 2027", "28 Dec 2026 – 3 Jan 2027", or one date for a day trip. */
export function formatDateRange(start: string, end: string): string {
  if (start === end) return formatDate(start)
  const sameYear = start.slice(0, 4) === end.slice(0, 4)
  const sameMonth = sameYear && start.slice(5, 7) === end.slice(5, 7)
  if (sameMonth) return `${Number(start.slice(8, 10))} – ${formatDate(end)}`
  return `${sameYear ? dayMonth.format(parse(start)) : formatDate(start)} – ${formatDate(end)}`
}

/** A short line about when the trip is, from the person's own today. */
export function whenLine(trip: { startDate: string; endDate: string; status?: TripStatus }, today: string): string {
  if (trip.status === 'Cancelled') return 'Cancelled'
  const toStart = daysBetween(today, trip.startDate)
  const total = daysBetween(trip.startDate, trip.endDate) + 1
  if (toStart > 1) return `Starts in ${toStart} days`
  if (toStart === 1) return 'Starts tomorrow'
  if (toStart === 0) return 'Starts today'
  const day = -toStart + 1
  if (day <= total) return `Day ${day} of ${total}`
  const ago = daysBetween(trip.endDate, today)
  return ago === 1 ? 'Ended yesterday' : ago < 60 ? `Ended ${ago} days ago` : `Ended ${formatDate(trip.endDate)}`
}

/** "09:30" from the API's "09:30:00". */
export const shortTime = (time: string | null) => (time ? time.slice(0, 5) : null)

/** "Mon 5 Jan, 06:15" for a wall-clock journey time. */
export function formatLocalDateTime(value: string): string {
  return `${formatDayHeading(value.slice(0, 10))}, ${value.slice(11, 16)}`
}

export function formatMoney(amount: number, currency: string): string {
  try {
    return new Intl.NumberFormat('en-IN', { style: 'currency', currency, maximumFractionDigits: amount % 1 === 0 ? 0 : 2 }).format(amount)
  } catch {
    return `${amount.toFixed(2)} ${currency}`
  }
}

export function formatBytes(bytes: number): string {
  if (bytes >= 1024 ** 3) return `${Number((bytes / 1024 ** 3).toFixed(1))} GB`
  if (bytes < 1024) return `${bytes} B`
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} KB`
  return `${(bytes / (1024 * 1024)).toFixed(1)} MB`
}

/** The device's IANA time zone, or UTC when the browser can't say. */
export function deviceTimeZone(): string {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || 'UTC'
  } catch {
    return 'UTC'
  }
}

export function timeZoneOptions(current: string): string[] {
  const all = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : []
  return Array.from(new Set(['UTC', current, ...all])).filter((z) => z === 'UTC' || z.includes('/'))
}

/** Moves an item one place up or down; returns the new order of ids. */
export function moved<T extends { id: string }>(items: readonly T[], id: string, by: -1 | 1): string[] {
  const ids = items.map((i) => i.id)
  const from = ids.indexOf(id)
  const to = from + by
  if (from < 0 || to < 0 || to >= ids.length) return ids
  ;[ids[from], ids[to]] = [ids[to], ids[from]]
  return ids
}
