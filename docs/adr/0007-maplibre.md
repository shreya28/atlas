# ADR-0007: MapLibre GL JS with free vector tiles
Status: Proposed (awaiting M0 approval) · Date: 2026-12-20

## Options
Mapbox (≈50k free loads/month, card on file, per-load billing above that), Google Maps Platform (per-API free caps, billing account required), MapLibre (open-source renderer, tiles from OpenFreeMap with no key, or MapTiler's free tier).

## Decision
MapLibre GL JS + OpenFreeMap tiles; spatial logic in PostGIS; geocoding and routing proxied through the backend (Photon / OpenRouteService), behind provider interfaces.

## Consequences
+ No key in the frontend, no surprise bills, no vendor lock-in.
- Fewer premium POI features than Google; our own Destinations DB fills that gap. The style is customised to the Atlas palette.
