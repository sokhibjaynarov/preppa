import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookSettings, DeliveryTerms, MenuOrders, Order } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

// 19-qadam: the cook's "Yetkazish" screen (K1/K2), the order card's pickup/taxi buttons, "Bugun" counts.
const maplibre = vi.hoisted(() => ({ fake: null as unknown as ReturnType<typeof import('../map/fakeMaplibre.ts').createFakeMaplibre> }))
vi.mock('maplibre-gl', async () => {
  const { createFakeMaplibre } = await import('../map/fakeMaplibre.ts')
  maplibre.fake = createFakeMaplibre()
  return maplibre.fake.module
})
vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => true }))

const unset: DeliveryTerms = {
  mode: 'fixed',
  fixedFee: 0,
  baseFee: 0,
  perKmFee: 0,
  maxRadiusKm: null,
  kitchen: null,
  freeFromSubtotal: null,
  freeFromPortions: null,
  freeWithinKm: null,
  pickup: { enabled: false, text: null, landmark: null, note: null, point: null },
  configured: false,
}

const distance: DeliveryTerms = {
  ...unset,
  mode: 'distance',
  baseFee: 10000,
  perKmFee: 2000,
  maxRadiusKm: 7,
  kitchen: { lat: 41.3111, lng: 69.2797 },
  configured: true,
}

const settings = {
  displayName: 'Malika opa', photoUrl: null, district: null, workDays: [1, 2, 3, 4, 5], defaultDeadline: null, defaultDeliveryFrom: null,
  defaultDeliveryTo: null, cardNumber: null, cardHolder: null, language: 'uz', notifyEachOrder: false,
  subscription: { status: 'trial', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null }, bot: null,
} as CookSettings

describe('Yetkazish screen (K1/K2)', () => {
  afterEach(() => setLanguage(null))

  it('Settings has a "Yetkazish" row with the current way, opening the screen; no fee field there any more', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/settings': settings, 'GET /api/cook/delivery': distance })
    renderCook(api, { name: 'settings' })

    const row = await screen.findByRole('button', { name: /Yetkazish shartlari/ })
    expect(within(row).getByText('Masofaga qarab')).toBeInTheDocument()
    expect(screen.queryByLabelText(/Shaxsiy manzilga yetkazish/)).not.toBeInTheDocument()
    await user.click(row)

    expect(await screen.findByRole('heading', { name: 'Yetkazish shartlari' })).toBeInTheDocument()
  })

  it('fixed fee with a portions condition and pickup: the preview follows, the save sends it all', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/delivery': unset,
      'PUT /api/cook/delivery': (body: unknown) => ({ ...unset, ...(body as object), configured: true }),
    })
    renderCook(api, { name: 'delivery' })

    await user.click(await screen.findByRole('radio', { name: /Qat'iy narx/ }))
    await user.clear(screen.getByLabelText("Yetkazish narxi (so'm)"))
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '8000')
    await user.click(screen.getByRole('checkbox', { name: "Ma'lum shartda yetkazish bepul bo'lsin" }))
    await user.type(screen.getByLabelText('Porsiyadan'), '5')
    await user.click(screen.getByRole('checkbox', { name: 'Mijoz o\'zi kelib olib ketishi mumkin' }))
    await user.type(screen.getByLabelText('Olib ketish manzili'), 'Amir Temur 12')

    const preview = screen.getByRole('region', { name: 'Mijoz shunday ko\'radi' })
    expect(within(preview).getByText("Yetkazish: 8 000 so'm.")).toBeInTheDocument()
    expect(within(preview).getByText('5 porsiyadan — yetkazish bepul.')).toBeInTheDocument()
    expect(within(preview).getByText('Olib ketish mumkin — bepul.')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()
    // Said once, not left in the form, which may be changed again.
    expect(within(screen.getByRole('main')).queryByText('Saqlandi')).not.toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({
      mode: 'fixed',
      fixedFee: 8000,
      freeFromPortions: 5,
      freeFromSubtotal: null,
      freeWithinKm: null,
      pickup: { enabled: true, text: 'Amir Temur 12' },
    })
  })

  it('distance shows the map, the fees, the radius and an example; taxi explains who pays', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/delivery': distance })
    renderCook(api, { name: 'delivery' })

    expect(await screen.findByLabelText("Boshlang'ich narx (so'm)")).toHaveValue('10000')
    expect(screen.getByLabelText("Har km uchun (so'm)")).toHaveValue('2000')
    expect(screen.getByLabelText('Eng uzoq masofa (km)')).toHaveValue('7')
    expect(screen.getByText("Misol: 1 km — 12 000 so'm, 3 km — 16 000 so'm, 5 km — 20 000 so'm")).toBeInTheDocument()
    expect(screen.getByText(/to'g'ri chiziq/)).toBeInTheDocument()
    // The kitchen and the pickup place are not where an order goes to, as the map of an address says.
    expect(screen.getByText('Xaritani bosing yoki pinni suring.')).toBeInTheDocument()

    await user.click(screen.getByRole('radio', { name: /Taksi narxida/ }))
    expect(screen.queryByLabelText("Boshlang'ich narx (so'm)")).not.toBeInTheDocument()
    expect(screen.getByText(/Mijoz taksi haydovchisiga o'zi to'laydi/)).toBeInTheDocument()
  })

  it('does not save pickup without its place, nor distance without the kitchen point', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/delivery': unset })
    renderCook(api, { name: 'delivery' })

    await user.click(await screen.findByRole('checkbox', { name: 'Mijoz o\'zi kelib olib ketishi mumkin' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Olib ketish manzilini yozing')).toBeInTheDocument()

    await user.click(screen.getByRole('checkbox', { name: 'Mijoz o\'zi kelib olib ketishi mumkin' }))
    await user.click(screen.getByRole('radio', { name: /Masofaga qarab/ }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Oshxona joyini xaritada belgilang')).toBeInTheDocument()
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)
  })

  // The server measures "Km ichida" from the kitchen in every way of delivering, and refuses the terms without that point.
  it.each([/Qat'iy narx/, /Taksi narxida/])('a free distance asks for the kitchen on the map under its field: %s', async (way) => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/delivery': { ...unset, fixedFee: 10000, configured: true },
      'GET /api/maps/config': { styleUrl: 'https://tiles.example.test/styles/liberty' },
      'PUT /api/cook/delivery': (body: unknown) => ({ ...unset, ...(body as object), configured: true }),
    })
    renderCook(api, { name: 'delivery' })
    await user.click(await screen.findByRole('radio', { name: way }))
    await user.click(screen.getByRole('checkbox', { name: "Ma'lum shartda yetkazish bepul bo'lsin" }))
    await user.type(screen.getByLabelText('Porsiyadan'), '5')
    expect(screen.queryByText("Oshxona nuqtasini mijozlar ko'rmaydi.")).not.toBeInTheDocument()

    await user.type(screen.getByLabelText('Km ichida'), '2')
    expect(screen.getByText("Oshxona nuqtasini mijozlar ko'rmaydi.")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Oshxona joyini xaritada belgilang')).toHaveFocus()
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)

    await vi.waitFor(() => expect(maplibre.fake.maps.length).toBeGreaterThan(0))
    act(() => maplibre.fake.maps.at(-1)!.events.fire('click', { lngLat: { lat: 41.35, lng: 69.28 } }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ freeFromPortions: 5, freeWithinKm: 2, kitchen: { lat: 41.35, lng: 69.28 } })
  })

  it('does not save a pickup point that customers are to see and that is not on the map', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/delivery': { ...unset, configured: true },
      'PUT /api/cook/delivery': (body: unknown) => ({ ...unset, ...(body as object), configured: true }),
    })
    renderCook(api, { name: 'delivery' })
    await user.click(await screen.findByRole('checkbox', { name: "Mijoz o'zi kelib olib ketishi mumkin" }))
    await user.type(screen.getByLabelText('Olib ketish manzili'), 'Chilonzor 5')
    const shown = screen.getByRole('checkbox', { name: "Mijozga xaritadagi nuqtani ko'rsatish" })
    await user.click(shown)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByText('Manzilni xaritada belgilang')).toHaveFocus()
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)

    await user.click(shown)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ pickup: { enabled: true, text: 'Chilonzor 5', point: null } })
  })

  it('the start checklist asks for the delivery terms', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': { botReady: true, botUsername: 'malika_bot', mainMiniApp: true, groupLinkCreated: true, groups: 1, addresses: 1, dishes: 1, menuCreated: true, deliveryConfigured: false },
    })
    renderCook(api)
    expect(await screen.findByText('Keyingi qadam: Yetkazish shartlarini belgilang')).toBeInTheDocument()
  })
})

const base: Order = {
  id: 31,
  menuId: 5,
  customerId: 21,
  customerName: 'Dilnoza',
  customerPhone: '+998901112233',
  addressId: null,
  addressName: 'Amir Temur 12',
  address: { kind: 'shared', name: 'Amir Temur 12', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
  status: 'preparing',
  items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }],
  subtotal: 60000,
  deliveryFee: 0,
  discount: 0,
  total: 60000,
  paymentMethod: 'cash',
  paidStatus: 'unpaid',
  comment: null,
  createdAt: '2026-12-05T04:00:00Z',
  paid: 0,
  fulfillment: 'pickup',
  deliveryKm: null,
  customerPaysDriver: false,
  readyAt: null,
}

describe('order card: pickup and taxi', () => {
  it('pickup: "Olib ketish", then "Tayyor" (the bot tells the customer) and "Berildi"', async () => {
    const user = userEvent.setup()
    let readyAt: string | null = null
    let status: Order['status'] = 'preparing'
    const orders = (): MenuOrders => ({ orders: [{ ...base, readyAt, status }], dishes: [], addresses: [] })
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({ menu: menu({ status: 'closed' }) }),
      'GET /api/cook/menus/5/orders': () => orders(),
      'POST /api/cook/orders/31/ready': () => {
        readyAt = '2026-12-05T07:00:00Z'
        return undefined
      },
      'POST /api/cook/orders/31/complete': () => {
        status = 'delivered'
        return undefined
      },
    })
    renderCook(api, { name: 'orders' })

    const row = (await screen.findByText('Dilnoza')).closest('li') as HTMLElement
    expect(within(row).getByText('Olib ketish')).toBeInTheDocument()
    await user.click(within(row).getByRole('button', { name: 'Tayyor' }))
    expect(await within(row).findByText('Tayyor ✓')).toBeInTheDocument()
    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/orders/31/ready')).toBe(true)

    await user.click(within(row).getByRole('button', { name: 'Berildi' }))
    expect(await within(row).findByText('Yetkazildi')).toBeInTheDocument()
  })

  it('"Saytdan" on an order whose cart came from the public site, and only there', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: menu({ status: 'closed' }) }),
      'GET /api/cook/menus/5/orders': { orders: [{ ...base, source: 'site' }, { ...base, id: 32, customerName: 'Aziz', source: null }], dishes: [], addresses: [] },
    })
    renderCook(api, { name: 'orders' })

    expect(within((await screen.findByText('Dilnoza')).closest('li')!).getByText('Saytdan')).toBeInTheDocument()
    expect(within(screen.getByText('Aziz').closest('li')!).queryByText('Saytdan')).not.toBeInTheDocument()
  })

  it('taxi: the badge says who pays the driver; only "Berildi"', async () => {
    const taxi: Order = { ...base, id: 32, customerName: 'Aziz', fulfillment: 'taxi', customerPaysDriver: true, addressId: 30, addressName: 'Uy' }
    const free: Order = { ...taxi, id: 33, customerName: 'Bobur', customerPaysDriver: false }
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: menu({ status: 'closed' }) }),
      'GET /api/cook/menus/5/orders': { orders: [taxi, free], dishes: [], addresses: [] },
    })
    renderCook(api, { name: 'orders' })

    const aziz = (await screen.findByText('Aziz')).closest('li') as HTMLElement
    expect(within(aziz).getByText('Yetkazish: taksi')).toBeInTheDocument()
    expect(within(aziz).getByText("Mijoz haydovchiga to'laydi")).toBeInTheDocument()
    expect(within(aziz).queryByRole('button', { name: 'Tayyor' })).not.toBeInTheDocument()
    expect(within(aziz).getByRole('button', { name: 'Berildi' })).toBeInTheDocument()
    const bobur = (await screen.findByText('Bobur')).closest('li') as HTMLElement
    expect(within(bobur).getByText("Bepul — taksini siz to'laysiz")).toBeInTheDocument()
  })

  it('"Bugun" counts pickup and taxi orders; there are no bonus rules any more', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/today': today({ menu: menu({ status: 'open' }), orders: 4, pickupOrders: 1, taxiOrders: 2 }) })
    renderCook(api)

    expect(await screen.findByText('Olib ketish: 1')).toBeInTheDocument()
    expect(screen.getByText('Taksi: 2')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Ko'proq" }))
    expect(screen.queryByRole('button', { name: /Bonus/ })).not.toBeInTheDocument()
  })
})

describe('Yetkazish: what is not on the screen, and a draft', () => {
  afterEach(() => {
    sessionStorage.clear()
    localStorage.clear()
  })

  const server = (terms: DeliveryTerms) =>
    fakeApi({ 'GET /api/cook/delivery': terms, 'PUT /api/cook/delivery': (body: unknown) => ({ ...terms, ...(body as object) }) })

  it.each([
    ['Eng uzoq masofa (km)', '999', { maxRadiusKm: 7 }],
    ["Har km uchun (so'm)", '5000000', { perKmFee: 2000 }],
  ])('a refused value of a hidden field (%s) is not sent: the saved one is', async (label, typed, kept) => {
    const user = userEvent.setup()
    const { api, calls } = server(distance)
    renderCook(api, { name: 'delivery' })
    const field = await screen.findByLabelText(label)
    await user.clear(field)
    await user.type(field, typed)
    await user.click(screen.getByRole('radio', { name: /Qat'iy narx/ }))
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '8000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ mode: 'fixed', fixedFee: 8000, ...kept })
  })

  it.each([
    ['unreadable', 'not json'],
    ['from a release without some of its fields', '{"mode":"fixed","fixedFee":"9000"}'],
  ])('a draft %s does not break the screen', async (_, form) => {
    sessionStorage.setItem('preppa.addressDraft.delivery', JSON.stringify({ addressId: null, values: { form }, savedAt: Date.now() }))
    renderCook(server(distance).api, { name: 'delivery' })

    expect(await screen.findByRole('button', { name: 'Saqlash' })).toBeInTheDocument()
  })
})
