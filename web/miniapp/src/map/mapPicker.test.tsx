import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fakeApi } from '../test/fakeApi.ts'
import { createFakeMaplibre } from './fakeMaplibre.ts'

const maplibre = vi.hoisted(() => ({ fake: null as unknown as ReturnType<typeof createFakeMaplibre> }))
vi.mock('maplibre-gl', async () => {
  const { createFakeMaplibre } = await import('./fakeMaplibre.ts')
  maplibre.fake = createFakeMaplibre()
  return maplibre.fake.module
})
const webgl = vi.hoisted(() => ({ supported: true }))
vi.mock('./webgl.ts', () => ({ hasWebGL: () => webgl.supported }))
const location = vi.hoisted(() => ({
  isSupported: () => true,
  isMounted: () => true,
  mount: async () => {},
  requestLocation: vi.fn(async (): Promise<{ latitude: number; longitude: number } | null> => null),
}))
vi.mock('@tma.js/sdk-react', () => ({ locationManager: location }))

const { MapPicker } = await import('./MapPicker.tsx')
const { mapTiming } = await import('./loadMap.ts')
await import('maplibre-gl')

const styleUrl = 'https://tiles.example.test/styles/liberty'
type Point = { lat: number; lng: number }

function Picker({ api, initial = null, onChange }: { api: ReturnType<typeof fakeApi>['api']; initial?: Point | null; onChange: (point: Point) => void }) {
  const [point, setPoint] = useState<Point | null>(initial)
  return (
    <MapPicker
      api={api}
      value={point}
      onChange={(next) => {
        setPoint(next)
        onChange(next)
      }}
      fallback={<button type="button">Joylashuvni bot orqali yuborish</button>}
    />
  )
}

function renderPicker(initial: Point | null = null) {
  const onChange = vi.fn()
  const { api, calls } = fakeApi({ 'GET /api/maps/config': { styleUrl } })
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } })
  render(
    <QueryClientProvider client={client}>
      <Picker api={api} initial={initial} onChange={onChange} />
    </QueryClientProvider>,
  )
  return { onChange, calls }
}

async function mapReady() {
  await vi.waitFor(() => expect(maplibre.fake.maps).toHaveLength(1))
  const map = maplibre.fake.maps[0]!
  act(() => map.events.fire('load'))
  return map
}

describe('MapPicker', () => {
  beforeEach(() => {
    webgl.supported = true
    maplibre.fake?.reset()
    location.requestLocation.mockReset()
  })
  afterEach(() => vi.useRealTimers())

  it('opens the style URL the API gives, with the OSM attribution always expanded', async () => {
    renderPicker()
    const map = await mapReady()

    expect(map.options.style).toBe(styleUrl)
    expect(map.options.attributionControl).toBe(false)
    expect(maplibre.fake.attributions).toEqual([{ compact: false }])
    expect(map.controls).toHaveLength(1)
  })

  it('puts the pin on "Hozirgi joylashuvim" and saves that point', async () => {
    const user = userEvent.setup()
    location.requestLocation.mockResolvedValue({ latitude: 41.311081, longitude: 69.240562 })
    const { onChange } = renderPicker()
    const map = await mapReady()

    await user.click(screen.getByRole('button', { name: 'Hozirgi joylashuvim' }))

    expect(onChange).toHaveBeenLastCalledWith({ lat: 41.311081, lng: 69.240562 })
    const pin = maplibre.fake.markers[0]!
    await vi.waitFor(() => expect(pin.lngLat).toEqual({ lat: 41.311081, lng: 69.240562 }))
    expect(pin.map).toBe(map)
    expect(pin.options.draggable).toBe(true)
  })

  it('tells the user to mark the point by hand when the location is refused', async () => {
    const user = userEvent.setup()
    location.requestLocation.mockResolvedValue(null)
    const { onChange } = renderPicker()
    await mapReady()

    await user.click(screen.getByRole('button', { name: 'Hozirgi joylashuvim' }))

    expect(await screen.findByText(/Nuqtani xaritada belgilang/)).toBeInTheDocument()
    expect(onChange).not.toHaveBeenCalled()
  })

  it('moves the saved point when the pin is dragged or the map is tapped', async () => {
    const { onChange } = renderPicker({ lat: 41.3, lng: 69.2 })
    const map = await mapReady()
    const pin = maplibre.fake.markers[0]!
    expect(pin.lngLat).toEqual({ lat: 41.3, lng: 69.2 })

    pin.setLngLat([69.25, 41.32])
    act(() => pin.events.fire('dragend'))
    expect(onChange).toHaveBeenLastCalledWith({ lat: 41.32, lng: 69.25 })

    act(() => map.events.fire('click', { lngLat: { lat: 41.35, lng: 69.28 } }))
    expect(onChange).toHaveBeenLastCalledWith({ lat: 41.35, lng: 69.28 })
    expect(pin.lngLat).toEqual({ lat: 41.35, lng: 69.28 })
  })

  it('offers the bot fallback without WebGL, and does not load MapLibre', async () => {
    webgl.supported = false
    const { calls } = renderPicker()

    expect(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).toBeInTheDocument()
    expect(maplibre.fake?.maps ?? []).toHaveLength(0)
    expect(calls).toHaveLength(0)
  })

  it('offers the bot fallback when the map does not load in 10 seconds', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    renderPicker()
    await vi.waitFor(() => expect(maplibre.fake.maps).toHaveLength(1))
    expect(screen.queryByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).not.toBeInTheDocument()

    await act(async () => {
      await vi.advanceTimersByTimeAsync(mapTiming.loadTimeoutMs)
    })

    expect(mapTiming.loadTimeoutMs).toBe(10_000)
    expect(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).toBeInTheDocument()
    expect(maplibre.fake.maps[0]!.remove).toHaveBeenCalled()
  })

  it('offers the bot fallback when the style or tiles fail before the map loads', async () => {
    renderPicker()
    await vi.waitFor(() => expect(maplibre.fake.maps).toHaveLength(1))

    act(() => maplibre.fake.maps[0]!.events.fire('error', { error: new Error('style 503') }))

    expect(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).toBeInTheDocument()
  })

  it('keeps the map after a single tile error once it has loaded', async () => {
    renderPicker()
    const map = await mapReady()

    act(() => map.events.fire('error', { error: new Error('tile 404') }))

    expect(screen.queryByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).not.toBeInTheDocument()
  })
})
