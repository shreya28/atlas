import { useQuery } from '@tanstack/react-query'
import { apiGet, apiSend } from './api'
import { bucketKey, catalogueKey, type DestinationCard, type SourceNote } from './destinations'

export type MapPlace = { slug: string; name: string; kind: string; countryCode: string; budgetLevel: number; latitude: number; longitude: number }
export type Sight = { id: string; name: string; kind: SightKind; description: string | null; latitude: number; longitude: number; distanceKm: number; wikidataUrl: string }
export type SightKind = 'museum' | 'worship' | 'historic' | 'nature' | 'landmark'
export type VisitedPlace = { place: DestinationCard; year: number | null; markedAt: string }
export type RouteStop = { slug: string; name: string; latitude: number; longitude: number; legKm: number | null }
export type CollectionRoute = { id: string; name: string; stops: RouteStop[]; totalKm: number }
export type NearPoint = { places: { place: DestinationCard; distanceKm: number }[]; sights: Sight[]; radiusKm: number }
export type MapFilters = { continent?: string; budget?: number; month?: number; style?: string }

export const sightKinds: Record<SightKind, string> = {
  museum: 'Museum',
  worship: 'Place of worship',
  historic: 'Historic site',
  nature: 'Nature',
  landmark: 'Landmark',
}

/** "Museum, art museum in Jaipur", or just the description when it already starts with the kind ("museum in Jaipur"). */
export function sightLine(kind: SightKind, description: string | null): string {
  const label = sightKinds[kind]
  if (!description) return label
  if (description.toLowerCase().startsWith(label.toLowerCase())) return description.charAt(0).toUpperCase() + description.slice(1)
  return `${label}, ${description}`
}

function filterQuery(f: MapFilters): string {
  const qs = new URLSearchParams()
  if (f.continent) qs.set('continent', f.continent)
  if (f.budget) qs.set('budget', String(f.budget))
  if (f.month) qs.set('month', String(f.month))
  if (f.style) qs.set('style', f.style)
  const s = qs.toString()
  return s ? `?${s}` : ''
}

export function useMapPlaces(filters: MapFilters) {
  return useQuery({
    queryKey: [...catalogueKey, 'map', filters],
    queryFn: ({ signal }) => apiGet<{ places: MapPlace[]; total: number }>(`/api/v1/map/places${filterQuery(filters)}`, { signal }),
    staleTime: 5 * 60_000,
    placeholderData: (previous) => previous,
  })
}

export function useSights(slug: string, radiusKm = 25) {
  return useQuery({
    queryKey: [...catalogueKey, 'sights', slug, radiusKm],
    queryFn: ({ signal }) =>
      apiGet<{ sights: Sight[]; radiusKm: number; source: SourceNote }>(`/api/v1/destinations/${encodeURIComponent(slug)}/attractions?radiusKm=${radiusKm}`, { signal }),
    staleTime: 10 * 60_000,
  })
}

export function useNearPoint(point: { latitude: number; longitude: number } | null, radiusKm = 100) {
  return useQuery({
    queryKey: [...catalogueKey, 'near', point, radiusKm],
    queryFn: ({ signal }) =>
      apiGet<NearPoint>(`/api/v1/map/near?lat=${point!.latitude.toFixed(5)}&lon=${point!.longitude.toFixed(5)}&radiusKm=${radiusKm}`, { signal }),
    enabled: point !== null,
  })
}

export function useVisitedPlaces(enabled = true) {
  return useQuery({
    queryKey: [...bucketKey, 'visited'],
    queryFn: ({ signal }) => apiGet<VisitedPlace[]>('/api/v1/me/visited-places', { signal }),
    enabled,
  })
}

export function useCollectionRoute(id: string | null) {
  return useQuery({
    queryKey: [...bucketKey, 'route', id],
    queryFn: ({ signal }) => apiGet<CollectionRoute>(`/api/v1/me/collections/${encodeURIComponent(id!)}/route`, { signal }),
    enabled: id !== null,
  })
}

export const setVisited = ({ slug, visited, year }: { slug: string; visited: boolean; year?: number | null }) =>
  visited
    ? apiSend('PUT', `/api/v1/me/visited-places/${encodeURIComponent(slug)}`, { year: year ?? null })
    : apiSend('DELETE', `/api/v1/me/visited-places/${encodeURIComponent(slug)}`)

/** True when the browser can draw the map (WebGL). Checked once; some locked-down browsers and old devices cannot. */
let webgl: boolean | undefined
export function canDrawMaps(): boolean {
  if (webgl === undefined) {
    try {
      const canvas = document.createElement('canvas')
      webgl = !!(canvas.getContext('webgl2') ?? canvas.getContext('webgl'))
    } catch {
      webgl = false
    }
  }
  return webgl
}

/** Base map styles: OpenFreeMap (OpenStreetMap data, no key). Overridable for tests and self-hosting. */
export function mapStyleUrl(theme: 'light' | 'dark'): string {
  const env = import.meta.env
  return theme === 'dark'
    ? (env.VITE_MAP_STYLE_DARK ?? 'https://tiles.openfreemap.org/styles/dark')
    : (env.VITE_MAP_STYLE_LIGHT ?? 'https://tiles.openfreemap.org/styles/positron')
}

/** Bounding box [west, south, east, north] that fits every point, or null for none. */
export function boundsOf(points: { latitude: number; longitude: number }[]): [number, number, number, number] | null {
  if (points.length === 0) return null
  let [w, s, e, n] = [180, 90, -180, -90]
  for (const p of points) {
    w = Math.min(w, p.longitude)
    e = Math.max(e, p.longitude)
    s = Math.min(s, p.latitude)
    n = Math.max(n, p.latitude)
  }
  return [w, s, e, n]
}

export function inBounds(p: { latitude: number; longitude: number }, b: [number, number, number, number]): boolean {
  const [w, s, e, n] = b
  const lonOk = w <= e ? p.longitude >= w && p.longitude <= e : p.longitude >= w || p.longitude <= e // across the antimeridian
  return lonOk && p.latitude >= s && p.latitude <= n
}
