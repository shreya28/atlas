# ADR-0007: MapLibre GL JS with free vector tiles
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Options
Mapbox (≈50k free loads/month, card on file, per-load billing above that), Google Maps Platform (per-API free caps, billing account required), MapLibre (open-source renderer, tiles from OpenFreeMap with no key, or MapTiler's free tier).

## Decision
MapLibre GL JS + OpenFreeMap tiles; spatial logic in PostGIS; geocoding and routing proxied through the backend (Photon / OpenRouteService), behind provider interfaces.

## Consequences
+ No key in the frontend, no surprise bills, no vendor lock-in.
- Fewer premium POI features than Google; our own Destinations DB fills that gap. The style is customised to the Atlas palette.

## As implemented (M4, 2026-12-21)
- MapLibre GL JS 6.23 (BSD-3-Clause), loaded lazily: its ~1 MB module (263 kB gzipped) and worker are fetched only on pages that show a map. The worker URL is set explicitly (`setWorkerUrl`) because bundling moves it.
- Base maps: OpenFreeMap `positron` (light) and `dark` styles, no key. Overridable with `VITE_MAP_STYLE_LIGHT` / `VITE_MAP_STYLE_DARK` for self-hosting. Attribution (OpenFreeMap, OpenMapTiles, OpenStreetMap) stays visible.
- Atlas layers are drawn on top in the Atlas palette (places clustered, saved, visited, sights, route); the base style itself is not restyled yet. Cluster counts use the base style's fonts and are left out when a style has none.
- Route lines are straight great-circle legs between a collection's places, measured in PostGIS. Road routing and geocoding (Photon / OpenRouteService) are not built yet; they belong with trip planning.
- Every map has a text equivalent beside it (places in view, route stops, sights), and a designed message when WebGL is unavailable or the base map fails.
- For M13 hosting: the SPA's Content-Security-Policy must allow `https://tiles.openfreemap.org` (connect-src, img-src), `worker-src 'self' blob:`, and serve `.mjs` as JavaScript.
