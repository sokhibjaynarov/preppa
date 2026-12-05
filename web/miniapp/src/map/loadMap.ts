import type * as MapLibre from 'maplibre-gl'

export type MapLibreModule = typeof MapLibre

/** The style must load within this time, else the screen offers the bot fallback (tests read it). */
/** How often an open "send your location via the bot" request is asked about (tests shorten it). */
export const locationTiming = { pollMs: 2_000 }

export const mapTiming = { loadTimeoutMs: 10_000 }

/** Tashkent: the map's start when there is no point yet. */
export const defaultCenter = { lat: 41.311081, lng: 69.240562 }

let loading: Promise<MapLibreModule> | null = null

/**
 * The only import of MapLibre GL JS (and its CSS): dynamic, so it lands in the lazy `map` chunk (vite.config.ts) and
 * loads only on an address or map screen. `scripts/bundle-size.mjs` fails the build if it reaches the entry chunk.
 */
export function loadMap(): Promise<MapLibreModule> {
  loading ??= Promise.all([import('maplibre-gl'), import('maplibre-gl/dist/maplibre-gl.css')]).then(
    // The UMD build arrives as the default export.
    ([module]) => (module as unknown as { default?: MapLibreModule }).default ?? module,
  )
  loading.catch(() => {
    loading = null
  })
  return loading
}
