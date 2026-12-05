import { vi } from 'vitest'

// A stand-in for `maplibre-gl` (happy-dom has no WebGL): records maps, markers and controls, and lets a test fire
// map and marker events. Use with `vi.mock('maplibre-gl', () => fakeMaplibre.module)`.

type Handler = (event?: unknown) => void
type LngLat = { lng: number; lat: number }

function evented() {
  const handlers: Record<string, Handler[]> = {}
  return {
    handlers,
    on(event: string, handler: Handler) {
      ;(handlers[event] ??= []).push(handler)
    },
    fire(event: string, data?: unknown) {
      for (const handler of handlers[event] ?? []) handler(data)
    },
  }
}

export function createFakeMaplibre() {
  const maps: FakeMap[] = []
  const markers: FakeMarker[] = []
  const attributions: unknown[] = []

  class FakeMap {
    readonly options: Record<string, unknown>
    readonly controls: unknown[] = []
    readonly events = evented()
    readonly flyTo = vi.fn()
    readonly jumpTo = vi.fn()
    readonly fitBounds = vi.fn()
    readonly remove = vi.fn()
    constructor(options: Record<string, unknown>) {
      this.options = options
      maps.push(this)
    }
    on(event: string, handler: Handler) {
      this.events.on(event, handler)
      return this
    }
    addControl(control: unknown) {
      this.controls.push(control)
      return this
    }
  }

  class FakeMarker {
    readonly options: Record<string, unknown>
    readonly events = evented()
    readonly element = document.createElement('div')
    lngLat: LngLat | null = null
    map: FakeMap | null = null
    constructor(options: Record<string, unknown> = {}) {
      this.options = options
      markers.push(this)
    }
    setLngLat(value: [number, number] | LngLat) {
      this.lngLat = Array.isArray(value) ? { lng: value[0], lat: value[1] } : { lng: value.lng, lat: value.lat }
      return this
    }
    getLngLat() {
      return this.lngLat!
    }
    addTo(map: FakeMap) {
      this.map = map
      return this
    }
    getElement() {
      return this.element
    }
    on(event: string, handler: Handler) {
      this.events.on(event, handler)
      return this
    }
    remove() {
      this.map = null
      return this
    }
  }

  class FakeAttributionControl {
    readonly options: unknown
    constructor(options: unknown) {
      this.options = options
      attributions.push(options)
    }
  }

  class FakeLngLatBounds {
    readonly points: [number, number][] = []
    extend(point: [number, number]) {
      this.points.push(point)
      return this
    }
  }

  const module = { Map: FakeMap, Marker: FakeMarker, AttributionControl: FakeAttributionControl, LngLatBounds: FakeLngLatBounds }
  return {
    maps,
    markers,
    attributions,
    module: { default: module, ...module },
    reset() {
      maps.length = 0
      markers.length = 0
      attributions.length = 0
    },
  }
}
