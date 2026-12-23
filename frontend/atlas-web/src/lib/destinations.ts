import { useInfiniteQuery, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { apiGet, apiSend } from './api'
import { travelStyles, type DistanceUnit } from './session'

export type DestinationCard = {
  slug: string
  name: string
  kind: string
  countryCode: string
  countryName: string
  continent: string
  summary: string
  budgetLevel: number
  bestMonths: number[]
  styles: string[]
  latitude: number
  longitude: number
  isSaved: boolean
}

export type DestinationPage = { items: DestinationCard[]; total: number; nextCursor: string | null }
export type SourceNote = { covers: string; source: string; url: string | null; licence: string | null }
export type DestinationDetail = {
  place: DestinationCard
  currency: string | null
  nearby: { place: DestinationCard; distanceKm: number }[]
  inMyCollections: { id: string; name: string }[]
  sources: SourceNote[]
  visited: { year: number | null } | null
}
export type CountryOption = { code: string; name: string; continent: string; places: number }
export type DestinationFilters = { countries: CountryOption[]; continents: string[]; styles: string[]; kinds: string[]; total: number }
export type SavedPlace = { place: DestinationCard; savedAt: string }
export type CollectionSummary = { id: string; name: string; description: string | null; placeCount: number; previewNames: string[]; updatedAt: string }
export type CollectionDetail = { id: string; name: string; description: string | null; places: DestinationCard[]; createdAt: string; updatedAt: string }

export type SearchParams = {
  q?: string
  budget?: number
  continent?: string
  country?: string
  styles?: string[]
  month?: number
  sort?: 'relevance' | 'name' | 'budget'
  limit?: number
}

export const monthNames = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

export const budgetTiers: Record<number, { label: string; hint: string }> = {
  1: { label: 'Shoestring', hint: 'Hostels, street food, local transport' },
  2: { label: 'Moderate', hint: 'Simple hotels and the occasional splurge' },
  3: { label: 'Comfortable', hint: 'Good hotels, restaurants, taxis' },
  4: { label: 'Premium', hint: 'Among the more expensive places to travel' },
}

export const styleLabel = (value: string) => travelStyles.find((s) => s.value === value)?.label ?? value

export function searchQueryString(p: SearchParams, cursor?: string | null): string {
  const qs = new URLSearchParams()
  if (p.q?.trim()) qs.set('q', p.q.trim())
  if (p.budget) qs.set('budget', String(p.budget))
  if (p.continent) qs.set('continent', p.continent)
  if (p.country) qs.set('country', p.country)
  for (const s of p.styles ?? []) qs.append('style', s)
  if (p.month) qs.set('month', String(p.month))
  if (p.sort) qs.set('sort', p.sort)
  if (p.limit) qs.set('limit', String(p.limit))
  if (cursor) qs.set('cursor', cursor)
  const s = qs.toString()
  return s ? `?${s}` : ''
}

/** Keys for everything that shows a saved flag, so saving refreshes all of them. */
export const catalogueKey = ['catalogue'] as const
export const bucketKey = ['bucket'] as const

export function useDestinationSearch(params: SearchParams) {
  return useInfiniteQuery({
    queryKey: [...catalogueKey, 'search', params],
    queryFn: ({ pageParam, signal }) => apiGet<DestinationPage>(`/api/v1/destinations${searchQueryString(params, pageParam)}`, { signal }),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => last.nextCursor,
    staleTime: 60_000,
  })
}

/** Places that fit a description, for when nothing has the words that were typed. */
export function usePlaceSuggestions(text: string, enabled: boolean) {
  return useQuery({
    queryKey: [...catalogueKey, 'suggestions', text],
    queryFn: ({ signal }) => apiGet<{ items: DestinationCard[]; byMeaning: boolean }>(`/api/v1/destinations/suggestions?${new URLSearchParams({ q: text })}`, { signal }),
    staleTime: 60_000,
    enabled,
  })
}

export function useDestinationRow(params: SearchParams, enabled = true) {
  return useQuery({
    queryKey: [...catalogueKey, 'row', params],
    queryFn: ({ signal }) => apiGet<DestinationPage>(`/api/v1/destinations${searchQueryString(params)}`, { signal }),
    staleTime: 60_000,
    enabled,
  })
}

export function useDestinationFilters() {
  return useQuery({
    queryKey: ['catalogue-filters'],
    queryFn: ({ signal }) => apiGet<DestinationFilters>('/api/v1/destinations/filters', { signal }),
    staleTime: 10 * 60_000,
  })
}

export function useDestination(slug: string) {
  return useQuery({
    queryKey: [...catalogueKey, 'detail', slug],
    queryFn: ({ signal }) => apiGet<DestinationDetail>(`/api/v1/destinations/${encodeURIComponent(slug)}`, { signal }),
    staleTime: 60_000,
  })
}

export function useSavedPlaces(enabled = true) {
  return useQuery({
    queryKey: [...bucketKey, 'saved'],
    queryFn: ({ signal }) => apiGet<SavedPlace[]>('/api/v1/me/saved-places', { signal }),
    enabled,
  })
}

export function useCollections(enabled = true) {
  return useQuery({
    queryKey: [...bucketKey, 'collections'],
    queryFn: ({ signal }) => apiGet<CollectionSummary[]>('/api/v1/me/collections', { signal }),
    enabled,
  })
}

export function useCollection(id: string) {
  return useQuery({
    queryKey: [...bucketKey, 'collection', id],
    queryFn: ({ signal }) => apiGet<CollectionDetail>(`/api/v1/me/collections/${encodeURIComponent(id)}`, { signal }),
  })
}

/** Anything that changes the bucket list also changes saved flags shown in search and detail. */
export function useBucketMutation<TVars, TResult = void>(fn: (vars: TVars) => Promise<TResult>) {
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: fn,
    onSettled: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: bucketKey }),
        queryClient.invalidateQueries({ queryKey: catalogueKey }),
      ])
    },
  })
}

export const toggleSaved = ({ slug, save }: { slug: string; save: boolean }) =>
  apiSend(save ? 'PUT' : 'DELETE', `/api/v1/me/saved-places/${encodeURIComponent(slug)}`)

export const setInCollection = ({ id, slug, add }: { id: string; slug: string; add: boolean }) =>
  apiSend(add ? 'PUT' : 'DELETE', `/api/v1/me/collections/${encodeURIComponent(id)}/places/${encodeURIComponent(slug)}`)

/** "26.92° N, 75.82° E" */
export function formatCoordinates(lat: number, lon: number): string {
  const f = (v: number, pos: string, neg: string) => `${Math.abs(v).toFixed(2)}° ${v >= 0 ? pos : neg}`
  return `${f(lat, 'N', 'S')}, ${f(lon, 'E', 'W')}`
}

export function formatDistance(km: number, unit: DistanceUnit): string {
  const value = unit === 'mi' ? km * 0.621371 : km
  // Short walks read better in metres; anything under 10 keeps one decimal.
  if (unit === 'km' && km < 0.05) return 'under 50 m'
  if (unit === 'mi' && value < 0.1) return 'under 0.1 mi'
  if (unit === 'km' && km < 1) return `${Math.round((km * 1000) / 50) * 50} m`
  if (value < 10) return `${(Math.round(value * 10) / 10).toLocaleString()} ${unit}`
  const rounded = value >= 100 ? Math.round(value / 10) * 10 : Math.round(value)
  return `${rounded.toLocaleString()} ${unit}`
}

/** "October to March", "June to September", or a list when the months are not one run. */
export function describeMonths(months: number[]): string {
  if (months.length === 12) return 'All year'
  if (months.length === 0) return 'Not set'
  const set = new Set(months)
  // Find runs on a circular calendar, so Nov–Feb is one run.
  const start = [...set].find((m) => !set.has(m === 1 ? 12 : m - 1))
  if (start === undefined) return 'All year'
  const runs: number[][] = []
  for (let i = 0, m = start; i < 12; i++, m = (m % 12) + 1) {
    if (!set.has(m)) continue
    const prev = m === 1 ? 12 : m - 1
    if (runs.length && set.has(prev) && runs[runs.length - 1].includes(prev)) runs[runs.length - 1].push(m)
    else runs.push([m])
  }
  return runs
    .map((r) => (r.length === 1 ? monthNames[r[0] - 1] : `${monthNames[r[0] - 1]} to ${monthNames[r[r.length - 1] - 1]}`))
    .join(', ')
}

/** This month (1–12), read once per mount so a render stays pure. */
export function useCurrentMonth(): number {
  const [month] = useState(() => new Date().getMonth() + 1)
  return month
}
