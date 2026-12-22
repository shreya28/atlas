/// <reference types="vite/client" />

interface ImportMetaEnv {
  /** Base map style for the light theme (MapLibre style JSON URL). Defaults to OpenFreeMap Positron. */
  readonly VITE_MAP_STYLE_LIGHT?: string
  /** Base map style for the dark theme. Defaults to OpenFreeMap Dark. */
  readonly VITE_MAP_STYLE_DARK?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
