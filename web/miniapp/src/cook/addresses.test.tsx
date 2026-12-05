import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Address, CookSettings } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import { cookLaunchRoutes } from './launch.ts'

// Q12: shared addresses on the map and in the list; the form takes the point from the map, "Hozirgi joylashuvim" or,
// without a map, the cook's own bot (plan decision 7).
const maplibre = vi.hoisted(() => ({ fake: null as unknown as ReturnType<typeof import('../map/fakeMaplibre.ts').createFakeMaplibre> }))
vi.mock('maplibre-gl', async () => {
  const { createFakeMaplibre } = await import('../map/fakeMaplibre.ts')
  maplibre.fake = createFakeMaplibre()
  return maplibre.fake.module
})
const webgl = vi.hoisted(() => ({ supported: true }))
vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => webgl.supported }))
const telegram = vi.hoisted(() => ({ links: [] as string[] }))
vi.mock('@tma.js/sdk-react', () => {
  const outside = () => {
    throw new Error('outside Telegram')
  }
  const feature = new Proxy({}, { get: () => outside })
  return {
    init: outside,
    retrieveRawInitData: () => undefined,
    retrieveLaunchParams: outside,
    backButton: feature,
    mainButton: feature,
    miniApp: feature,
    themeParams: feature,
    requestWriteAccess: outside,
    locationManager: {
      isSupported: () => true,
      isMounted: () => true,
      mount: async () => {},
      requestLocation: async () => ({ latitude: 41.3385, longitude: 69.3342 }),
    },
    openTelegramLink: (url: string) => telegram.links.push(url),
  }
})

const { locationTiming } = await import('../map/loadMap.ts')
await import('maplibre-gl')

const styleUrl = 'https://tiles.example.test/styles/liberty'
const blank = { addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null, contactName: null, contactPhone: null }
const itPark: Address = { id: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, ...blank, addressText: "Mirzo Ulug'bek 1", deliveryFee: 5000, active: true }
const bank: Address = { id: 4, name: 'Bank', lat: 41.3, lng: 69.25, ...blank, deliveryFee: 7000, active: true }
const settings = { bot: { username: 'malika_bot', status: 'active', hasMainWebApp: true } } as CookSettings

describe('Manzillar (cook)', () => {
  beforeEach(() => {
    maplibre.fake?.reset()
    webgl.supported = true
    telegram.links.length = 0
  })
  afterEach(() => {
    locationTiming.pollMs = 2_000
  })

  it('shows the shared addresses on the map and in the list', async () => {
    const { api } = fakeApi({ 'GET /api/cook/addresses': [itPark, bank], 'GET /api/maps/config': { styleUrl } })

    renderCook(api, { name: 'addresses' })

    expect(await screen.findByText('IT Park')).toBeInTheDocument()
    expect(screen.getByText("Mirzo Ulug'bek 1")).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Xarita' })).toBeInTheDocument()
    await vi.waitFor(() => expect(maplibre.fake.markers).toHaveLength(2))
    expect(maplibre.fake.markers.map((marker) => marker.getElement().getAttribute('aria-label'))).toEqual(['1. IT Park', '2. Bank'])
    expect(maplibre.fake.markers[1]!.getLngLat()).toEqual({ lat: 41.3, lng: 69.25 })
  })

  it('adds an address with "Hozirgi joylashuvim" and every field', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/maps/config': { styleUrl }, 'POST /api/cook/addresses': itPark, 'GET /api/cook/addresses': [] })

    renderCook(api, { name: 'address' })
    await user.type(await screen.findByLabelText('Nomi'), 'IT Park')
    await user.click(screen.getByRole('button', { name: 'Hozirgi joylashuvim' }))
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), "Mirzo Ulug'bek 1")
    await user.type(screen.getByLabelText('Podyezd'), '1')
    await user.type(screen.getByLabelText('Qavat'), '3')
    await user.type(screen.getByLabelText("Mo'ljal"), 'Metro yonida')
    await user.type(screen.getByLabelText('Izoh (kuryer uchun)'), 'Qorovulga bering')
    await user.type(screen.getByLabelText("Mas'ul shaxs"), 'Zuhra')
    await user.type(screen.getByLabelText("Mas'ul telefoni"), '+998909998877')
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '5000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
      name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: "Mirzo Ulug'bek 1", entrance: '1', floor: '3', apartment: null,
      landmark: 'Metro yonida', note: 'Qorovulga bering', contactName: 'Zuhra', contactPhone: '+998909998877', deliveryFee: 5000,
    })
  })

  it("without a map takes the point through the cook's own bot", async () => {
    webgl.supported = false
    locationTiming.pollMs = 10
    const user = userEvent.setup()
    let polls = 0
    const { api, calls } = fakeApi({
      'GET /api/maps/config': { styleUrl },
      'GET /api/cook/settings': settings,
      'GET /api/cook/location-request': () => {
        polls += 1
        return polls > 2 ? { status: 'received', expiresAt: null, lat: 41.31, lng: 69.28 } : { status: polls === 1 ? 'none' : 'pending', expiresAt: null, lat: null, lng: null }
      },
      'POST /api/cook/location-request': { status: 'pending', expiresAt: null, lat: null, lng: null },
      'POST /api/cook/addresses': itPark,
      'GET /api/cook/addresses': [],
    })

    renderCook(api, { name: 'address' })
    await user.type(await screen.findByLabelText('Nomi'), 'IT Park')
    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))

    expect(await screen.findByText('Joylashuv olindi ✓')).toBeInTheDocument()
    expect(telegram.links).toEqual(['https://t.me/malika_bot'])
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '5000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.find((call) => call.path === '/api/cook/addresses' && call.method === 'POST')?.body).toMatchObject({ lat: 41.31, lng: 69.28 })
  })

  it("keeps the typing while the bot's chat is open, and gives it back when the form opens again (once)", async () => {
    webgl.supported = false
    window.sessionStorage.clear()
    window.localStorage.clear()
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/maps/config': { styleUrl },
      'GET /api/cook/settings': settings,
      'GET /api/cook/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
      'POST /api/cook/location-request': { status: 'pending', expiresAt: null, lat: null, lng: null },
    })

    const first = renderCook(api, { name: 'address' })
    await user.type(await screen.findByLabelText('Nomi'), 'IT Park')
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), 'Universitet 7')
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '5000')
    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))
    expect(telegram.links).toEqual(['https://t.me/malika_bot'])
    first.unmount() // Telegram closed the Mini App

    const second = renderCook(api, { name: 'address' })
    expect(await screen.findByLabelText('Nomi')).toHaveValue('IT Park')
    expect(screen.getByLabelText("Manzil (ko'cha, uy)")).toHaveValue('Universitet 7')
    expect(screen.getByLabelText("Yetkazish narxi (so'm)")).toHaveValue('5000')
    second.unmount()

    renderCook(api, { name: 'address' })
    expect(await screen.findByLabelText('Nomi')).toHaveValue('') // used up: a later new address starts empty
  })

  it('the bot\'s return button reopens the address form that was left, not Today', () => {
    window.sessionStorage.clear()
    window.localStorage.clear()
    expect(cookLaunchRoutes(null)).toEqual([{ name: 'today' }])
    expect(cookLaunchRoutes('orders')).toEqual([{ name: 'today' }])
    expect(cookLaunchRoutes('location')).toEqual([{ name: 'addresses' }, { name: 'address', id: undefined }])
    window.localStorage.setItem('oshpazim.addressDraft.cook', JSON.stringify({ addressId: 4, values: {}, savedAt: Date.now() }))
    expect(cookLaunchRoutes('location')).toEqual([{ name: 'addresses' }, { name: 'address', id: 4 }])
  })
})
