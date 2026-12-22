import type { Feature, FeatureCollection, Point as GeoPoint } from 'geojson'
import { MapLibreMap, NavigationControl, setWorkerUrl, type GeoJSONSource, type LayerSpecification, type MapLayerMouseEvent } from 'maplibre-gl'
import 'maplibre-gl/dist/maplibre-gl.css'
import workerUrl from 'maplibre-gl/dist/maplibre-gl-worker.mjs?url'
import { MapPinOff } from 'lucide-react'
import { useEffect, useEffectEvent, useLayoutEffect, useRef, useState } from 'react'
import { useTheme } from '@/lib/theme-context'
import { boundsOf, canDrawMaps, mapStyleUrl, type MapPlace, type RouteStop, type Sight } from '@/lib/map'
import { cn } from '@/lib/utils'

export type MapPoint = { slug: string; name: string; latitude: number; longitude: number }
export type Bounds = [number, number, number, number]

type Props = {
  /** Read by screen readers; the visible list next to the map carries the same information. */
  label: string
  places?: MapPlace[]
  saved?: MapPoint[]
  visited?: MapPoint[]
  route?: RouteStop[]
  sights?: Sight[]
  focus?: MapPoint
  selected?: string | null
  onSelect?: (slug: string) => void
  onViewChange?: (bounds: Bounds, center: { latitude: number; longitude: number }) => void
  /** Change this to fit the map to what it shows again (new filters, a new route). */
  fitKey?: string
  className?: string
}

type State = 'loading' | 'ready' | 'error'

// MapLibre finds its worker next to its own module, which bundling moves; point it at the emitted file instead.
setWorkerUrl(workerUrl)

const empty: FeatureCollection = { type: 'FeatureCollection', features: [] }

function points(items: { latitude: number; longitude: number }[] | undefined, props: (i: never) => Record<string, unknown>): FeatureCollection {
  if (!items?.length) return empty
  return {
    type: 'FeatureCollection',
    features: items.map((i): Feature => ({ type: 'Feature', geometry: { type: 'Point', coordinates: [i.longitude, i.latitude] }, properties: props(i as never) })),
  }
}

function line(stops: RouteStop[] | undefined): FeatureCollection {
  if (!stops || stops.length < 2) return empty
  return {
    type: 'FeatureCollection',
    features: [{ type: 'Feature', geometry: { type: 'LineString', coordinates: stops.map((s) => [s.longitude, s.latitude]) }, properties: {} }],
  }
}

const token = (name: string) => getComputedStyle(document.documentElement).getPropertyValue(name).trim() || '#1e4a38'

/**
 * The Atlas map: MapLibre over an OpenStreetMap base map. Draws catalogue places (clustered), saved and visited
 * places, a route and sights, all as circle layers, so nothing depends on the tile server's fonts.
 */
export default function AtlasMap({ label, places, saved, visited, route, sights, focus, selected, onSelect, onViewChange, fitKey, className }: Props) {
  const container = useRef<HTMLDivElement>(null)
  const mapRef = useRef<MapLibreMap | null>(null)
  const { resolved } = useTheme()
  const [state, setState] = useState<State>(() => (canDrawMaps() ? 'loading' : 'error'))
  const [noWebgl] = useState(() => !canDrawMaps())

  const data = {
    places: points(places, (p: MapPlace) => ({ slug: p.slug, name: p.name })),
    saved: points(saved, (p: MapPoint) => ({ slug: p.slug, name: p.name })),
    visited: points(visited, (p: MapPoint) => ({ slug: p.slug, name: p.name })),
    route: line(route),
    stops: points(route, (s: RouteStop) => ({ slug: s.slug, name: s.name })),
    sights: points(sights, (s: Sight) => ({ id: s.id, name: s.name })),
    focus: points(focus ? [focus] : [], (p: MapPoint) => ({ slug: p.slug, name: p.name })),
  }
  const dataRef = useRef(data)
  const selectedRef = useRef(selected)
  // Map event handlers read the latest props through these refs.
  useLayoutEffect(() => {
    dataRef.current = data
    selectedRef.current = selected
  })

  const select = useEffectEvent((slug: string) => onSelect?.(slug))
  const viewChanged = useEffectEvent((map: MapLibreMap) => {
    const b = map.getBounds()
    const c = map.getCenter()
    onViewChange?.([b.getWest(), b.getSouth(), b.getEast(), b.getNorth()], { latitude: c.lat, longitude: c.lng })
  })
  const fit = useEffectEvent((map: MapLibreMap, animate: boolean) => {
    const d = dataRef.current
    const pick = (fc: FeatureCollection) =>
      fc.features.map((f: Feature) => {
        const [longitude, latitude] = (f.geometry as GeoPoint).coordinates
        return { latitude, longitude }
      })
    const target = d.stops.features.length ? pick(d.stops) : d.focus.features.length ? [...pick(d.focus), ...pick(d.sights)] : pick(d.places)
    const b = boundsOf(target)
    if (!b) return
    if (b[0] === b[2] && b[1] === b[3]) map.jumpTo({ center: [b[0], b[1]], zoom: 11 })
    else map.fitBounds(b, { padding: 56, maxZoom: 12, duration: animate ? 600 : 0 })
  })

  // Create the map once; the theme effect below swaps the base style.
  useEffect(() => {
    if (noWebgl || !container.current) return
    const map = new MapLibreMap({
      container: container.current,
      style: mapStyleUrl(resolved),
      center: [20, 20],
      zoom: 1.2,
      attributionControl: { compact: true },
      cooperativeGestures: false,
      dragRotate: false,
      pitchWithRotate: false,
    })
    mapRef.current = map
    map.addControl(new NavigationControl({ showCompass: false }), 'top-right')
    map.touchZoomRotate.disableRotation()

    let loaded = false
    map.on('error', (e) => {
      // Before the first load this is the base style failing; later it is usually one missing tile, which is harmless.
      if (!loaded) setState('error')
      else if (import.meta.env.DEV) console.warn('Map:', e.error?.message)
    })
    map.on('style.load', () => addOverlays(map))
    map.on('load', () => {
      loaded = true
      setState('ready')
      fit(map, false)
      viewChanged(map)
    })
    map.on('moveend', () => viewChanged(map))

    const interactive = ['places-points', 'saved-points', 'visited-points', 'stops-points', 'focus-point']
    for (const layer of interactive) {
      map.on('click', layer, (e: MapLayerMouseEvent) => {
        const slug = e.features?.[0]?.properties?.slug as string | undefined
        if (slug) select(slug)
      })
      map.on('mouseenter', layer, () => (map.getCanvas().style.cursor = 'pointer'))
      map.on('mouseleave', layer, () => (map.getCanvas().style.cursor = ''))
    }
    map.on('click', 'places-clusters', async (e: MapLayerMouseEvent) => {
      const feature = e.features?.[0]
      if (!feature) return
      const zoom = await (map.getSource('places') as GeoJSONSource).getClusterExpansionZoom(feature.properties.cluster_id as number)
      map.easeTo({ center: (feature.geometry as GeoPoint).coordinates as [number, number], zoom })
    })
    map.on('mouseenter', 'places-clusters', () => (map.getCanvas().style.cursor = 'pointer'))
    map.on('mouseleave', 'places-clusters', () => (map.getCanvas().style.cursor = ''))

    return () => {
      map.remove()
      mapRef.current = null
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps -- created once; theme handled below
  }, [noWebgl])

  // Theme: swap the base style; overlays are added again on style.load.
  const firstTheme = useRef(resolved)
  useEffect(() => {
    if (resolved === firstTheme.current) return
    firstTheme.current = resolved
    mapRef.current?.setStyle(mapStyleUrl(resolved))
  }, [resolved])

  // Data changes.
  const placesJson = JSON.stringify(data.places)
  const savedJson = JSON.stringify(data.saved)
  const visitedJson = JSON.stringify(data.visited)
  const routeJson = JSON.stringify(data.stops)
  const sightsJson = JSON.stringify(data.sights)
  useEffect(() => {
    const map = mapRef.current
    if (!map || state !== 'ready') return
    const d = dataRef.current
    for (const [id, fc] of Object.entries(d)) (map.getSource(id) as GeoJSONSource | undefined)?.setData(fc)
  }, [state, placesJson, savedJson, visitedJson, routeJson, sightsJson])

  useEffect(() => {
    const map = mapRef.current
    if (!map || state !== 'ready' || !map.getLayer('places-selected')) return
    map.setFilter('places-selected', ['==', ['get', 'slug'], selected ?? ''])
  }, [state, selected])

  useEffect(() => {
    const map = mapRef.current
    if (map && state === 'ready') fit(map, true)
  }, [state, fitKey])

  function addOverlays(map: MapLibreMap) {
    const forest = token('--forest')
    const terracotta = token('--terracotta')
    const paper = token('--paper')
    const ink = token('--ink')
    const d = dataRef.current
    const source = (id: string, fc: FeatureCollection, extra: object = {}) => {
      if (!map.getSource(id)) map.addSource(id, { type: 'geojson', data: fc, ...extra })
    }
    const layer = (spec: LayerSpecification) => {
      if (!map.getLayer(spec.id)) map.addLayer(spec)
    }
    source('places', d.places, { cluster: true, clusterRadius: 44, clusterMaxZoom: 5 })
    source('route', d.route)
    source('stops', d.stops)
    source('saved', d.saved)
    source('visited', d.visited)
    source('sights', d.sights)
    source('focus', d.focus)

    layer({ id: 'route-line', type: 'line', source: 'route', paint: { 'line-color': terracotta, 'line-width': 3, 'line-dasharray': [2, 1.5] }, layout: { 'line-cap': 'round' } })
    layer({
      id: 'places-clusters', type: 'circle', source: 'places', filter: ['has', 'point_count'],
      paint: {
        'circle-color': forest, 'circle-opacity': 0.85, 'circle-stroke-color': paper, 'circle-stroke-width': 2,
        'circle-radius': ['step', ['get', 'point_count'], 12, 5, 16, 15, 21],
      },
    })
    // Counts need the base style's fonts; a style without glyphs (tests, some self-hosted styles) shows sizes only.
    if (map.getStyle().glyphs) {
      layer({
        id: 'places-count', type: 'symbol', source: 'places', filter: ['has', 'point_count'],
        layout: { 'text-field': ['get', 'point_count_abbreviated'], 'text-font': ['Noto Sans Regular'], 'text-size': 12, 'text-allow-overlap': true },
        paint: { 'text-color': token('--on-forest') },
      })
    }
    layer({
      id: 'places-points', type: 'circle', source: 'places', filter: ['!', ['has', 'point_count']],
      paint: { 'circle-color': forest, 'circle-radius': 6, 'circle-stroke-color': paper, 'circle-stroke-width': 2 },
    })
    layer({
      id: 'places-selected', type: 'circle', source: 'places', filter: ['==', ['get', 'slug'], selectedRef.current ?? ''],
      paint: { 'circle-color': 'rgba(0,0,0,0)', 'circle-radius': 11, 'circle-stroke-color': terracotta, 'circle-stroke-width': 3 },
    })
    layer({ id: 'sights-points', type: 'circle', source: 'sights', paint: { 'circle-color': terracotta, 'circle-radius': 5, 'circle-stroke-color': paper, 'circle-stroke-width': 1.5 } })
    layer({ id: 'visited-points', type: 'circle', source: 'visited', paint: { 'circle-color': 'rgba(0,0,0,0)', 'circle-radius': 8, 'circle-stroke-color': ink, 'circle-stroke-width': 2.5 } })
    layer({ id: 'saved-points', type: 'circle', source: 'saved', paint: { 'circle-color': terracotta, 'circle-radius': 5.5, 'circle-stroke-color': paper, 'circle-stroke-width': 2 } })
    layer({ id: 'stops-points', type: 'circle', source: 'stops', paint: { 'circle-color': paper, 'circle-radius': 6, 'circle-stroke-color': terracotta, 'circle-stroke-width': 3 } })
    layer({ id: 'focus-point', type: 'circle', source: 'focus', paint: { 'circle-color': forest, 'circle-radius': 9, 'circle-stroke-color': paper, 'circle-stroke-width': 3 } })
  }

  return (
    <div className={cn('relative overflow-hidden rounded-lg border border-line bg-surface', className)} data-map-state={state}>
      {/* Inline, because MapLibre's stylesheet sets position: relative on this element and outranks Tailwind's layer. */}
      <div ref={container} role="region" aria-label={label} style={{ position: 'absolute', inset: 0 }} />
      {state === 'loading' && (
        <p className="pointer-events-none absolute inset-x-0 top-1/2 -translate-y-1/2 text-center text-sm text-ink-muted">Loading the map…</p>
      )}
      {state === 'error' && (
        <div role="status" className="absolute inset-0 flex flex-col items-center justify-center gap-2 bg-surface p-6 text-center">
          <MapPinOff className="size-7 text-sage" strokeWidth={1.5} aria-hidden />
          <p className="font-medium text-ink">{noWebgl ? 'This browser can’t draw the map' : 'The map couldn’t be loaded'}</p>
          <p className="max-w-sm text-sm text-ink-muted">
            {noWebgl
              ? 'It needs WebGL, which is turned off or unavailable here. The list beside the map shows the same places.'
              : 'The map tiles didn’t arrive. Check your connection and reload; the list beside the map still works.'}
          </p>
        </div>
      )}
    </div>
  )
}
