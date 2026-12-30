import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CustomerAddress, CustomerDeliveryTerms, CustomerMe } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, deliveryTerms, groupRef, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { timing } from './queries.ts'

// Inside Telegram for the two permission requests; every other SDK feature is "outside Telegram".
const telegram = vi.hoisted(() => ({
  log: [] as string[],
  onPhone: () => {},
  writeAccess: 'allowed' as string,
}))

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
    requestPhoneAccess: async () => {
      telegram.log.push('requestPhoneAccess')
      telegram.onPhone()
      return 'sent'
    },
    requestWriteAccess: async () => {
      telegram.log.push('requestWriteAccess')
      return telegram.writeAccess
    },
    // "Hozirgi joylashuvim" works; the map itself does not (no WebGL in happy-dom), so the bot fallback shows.
    locationManager: {
      isSupported: () => true,
      isMounted: () => true,
      mount: async () => {},
      requestLocation: async () => ({ latitude: 41.2875, longitude: 69.2041 }),
    },
    openTelegramLink: outside,
  }
})

const bank: CustomerAddress = { ...itPark, id: 4, name: 'Bank', addressText: null, floor: null, isDefault: false }

/** A newcomer whose phone the bot verifies once Telegram shares the contact (after a few polls). */
function server(addresses: CustomerAddress[] | null, delivery: CustomerDeliveryTerms = deliveryTerms()) {
  const state = { verified: false, created: false, address: null as CustomerAddress | null, canMessage: false, personal: [] as CustomerAddress[] }
  telegram.onPhone = () => {
    // The webhook verifies a moment later: the app must poll /me to notice.
    setTimeout(() => {
      state.verified = true
    }, 30)
  }
  const current = (): CustomerMe =>
    me({
      cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', delivery },
      user: { firstName: 'Aziz', phone: state.verified ? '+998901234567' : null, language: 'uz' },
      phoneVerified: state.verified,
      profile: state.created ? { id: 9, address: state.address, canMessage: state.canMessage, remindersEnabled: false } : null,
    })

  const routes: Record<string, unknown> = {
    'GET /api/customer/me': () => current(),
    'GET /api/customer/menus/5': customerMenu(),
    'POST /api/customer/phone': () => {
      telegram.log.push('pending')
      return { status: 'pending', expiresAt: '2099-01-01T00:00:00Z' }
    },
    'POST /api/customer/profile': () => {
      if (!state.verified) throw new Error('profile before verification')
      state.created = true
      return current().profile
    },
    'PATCH /api/customer/profile': (body: unknown) => {
      state.address = [...(addresses ?? [])].find((address) => address.id === (body as { addressId: number }).addressId) ?? null
      return current()
    },
    'GET /api/customer/addresses': () => state.personal,
    'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
    'POST /api/customer/addresses': (body: unknown) => {
      // The server makes the first address the default.
      const created: CustomerAddress = { ...home, ...(body as Partial<CustomerAddress>), id: 30, kind: 'personal', isDefault: true }
      state.personal = [created]
      state.address = created
      return created
    },
    'POST /api/customer/menus/5/orders': (body: unknown) => {
      const pickup = (body as { fulfillment?: string }).fulfillment === 'pickup'
      return { order: customerOrder(pickup ? { fulfillment: 'pickup', addressId: null, addressName: 'Amir Temur 12', deliveryFee: 0 } : {}) }
    },
    'GET /api/customer/orders/40': customerOrder(),
    'POST /api/customer/write-access': () => {
      state.canMessage = true
      return undefined
    },
  }
  if (addresses) routes[`GET /api/customer/addresses?group=${groupRef}`] = () => [...addresses, ...state.personal]
  return { ...fakeApi(routes), state }
}

async function startOrder(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await user.click(await screen.findByRole('button', { name: 'Telefon raqamni yuborish' }))
}

describe('customer onboarding', () => {
  const saved = { ...timing }
  beforeEach(() => {
    telegram.log = []
    telegram.writeAccess = 'allowed'
    timing.phonePollMs = 20
  })
  afterEach(() => Object.assign(timing, saved))

  it('phone (pending first, then Telegram), profile after verification, the single group address, write access, then the cart', async () => {
    const user = userEvent.setup()
    const { api, calls, state } = server([itPark])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)

    expect(await screen.findByRole('heading', { name: 'Savat' }, { timeout: 3000 })).toBeInTheDocument()
    expect(telegram.log).toEqual(['pending', 'requestPhoneAccess', 'requestWriteAccess'])
    expect(calls.filter((call) => call.path === '/api/customer/me').length).toBeGreaterThan(2) // polled until verified
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 3, group: groupRef })
    expect(calls.some((call) => call.path === '/api/customer/write-access')).toBe(true)
    expect(screen.queryByRole('heading', { name: 'Manzilingizni tanlang' })).not.toBeInTheDocument() // single address: no question
    expect(state.address).toEqual(itPark)
    expect(screen.getByText('IT Park, 3-qavat')).toBeInTheDocument()
  })

  it("a newcomer with a cart from the cook's site (21-qadam): phone and address first, and the cart is still there", async () => {
    const user = userEvent.setup()
    const token = 'site-cart_site-cart_01'
    const { api, routes } = server([itPark])
    routes[`GET /api/customer/web-carts/${token}`] = { menuId: 5, lines: [{ menuItemId: 11, qty: 2 }] }
    renderCustomer(api, { menuId: null, groupRef, webCart: token })

    await user.click(await screen.findByRole('button', { name: 'Telefon raqamni yuborish' }))

    expect(await screen.findByRole('heading', { name: 'Savat' }, { timeout: 3000 })).toBeInTheDocument()
    expect(await screen.findByText("30 000 so'm × 2")).toBeInTheDocument()
  })

  it.each(['profile', 'address'])('a failed /me after the %s was saved shows the error with a retry, not a loader for ever', async (step) => {
    const user = userEvent.setup()
    // The own address is saved by a POST that answers with the address only, so `/me` is read again.
    const own = step === 'address'
    const { api, routes, state } = server(own ? null : [itPark])
    const me = routes['GET /api/customer/me'] as () => unknown
    let down = true
    routes['GET /api/customer/me'] = () => {
      if (down && (own ? state.address !== null : state.created)) throw new ApiError(500, {})
      return me()
    }
    renderCustomer(api, { menuId: 5, groupRef: own ? null : groupRef })

    await startOrder(user)
    if (own) {
      await user.type(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)', {}, { timeout: 3000 }), 'Uy')
      await user.click(screen.getByRole('button', { name: 'Hozirgi joylashuvim' }))
      await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), "Navoiy ko'chasi 12")
      await user.click(screen.getByRole('button', { name: 'Manzilni saqlash' }))
    }
    const alert = await screen.findByRole('alert', {}, { timeout: 3000 })
    expect(screen.queryByText('Yuklanmoqda…')).not.toBeInTheDocument()
    down = false
    await user.click(within(alert).getByRole('button', { name: 'Qaytadan urinish' }))

    expect(await screen.findByRole('heading', { name: 'Savat' }, { timeout: 3000 })).toBeInTheDocument()
  })

  it('lists only the group addresses when there are several', async () => {
    const user = userEvent.setup()
    const { api, calls } = server([itPark, bank])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)
    await user.click(await screen.findByRole('button', { name: /Bank/ }, { timeout: 3000 }))

    expect(await screen.findByRole('heading', { name: 'Savat' })).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 4, group: groupRef })
  })

  it('each step takes the focus to its heading: the button that led there is gone', async () => {
    const user = userEvent.setup()
    const { api } = server([itPark, bank])
    renderCustomer(api, { menuId: 5, groupRef })

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    const phone = await screen.findByRole('button', { name: 'Telefon raqamni yuborish' })
    const title = () => screen.getByRole('heading', { name: 'Birinchi kirish', level: 1 })
    expect(title()).toHaveFocus()

    act(() => phone.focus())
    await user.keyboard('{Enter}')
    await screen.findByRole('button', { name: /Bank/ }, { timeout: 3000 })
    expect(title()).toHaveFocus()

    act(() => screen.getByRole('button', { name: "Yangi manzil qo'shish" }).focus())
    await user.keyboard('{Enter}')
    expect(screen.getByRole('heading', { name: 'Yangi manzil' })).toHaveFocus()
  })

  it("without a group: a point on the map and the customer's own address, then the cart", async () => {
    const user = userEvent.setup()
    const { api, calls, state } = server(null)
    renderCustomer(api, { menuId: 5, groupRef: null })

    await startOrder(user)
    await user.type(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)', {}, { timeout: 3000 }), 'Uy')
    await user.click(screen.getByRole('button', { name: 'Hozirgi joylashuvim' }))
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), "Navoiy ko'chasi 12")
    await user.type(screen.getByLabelText('Xonadon'), '17')
    expect(screen.queryByText(/ofis/i)).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Manzilni saqlash' }))

    expect(await screen.findByRole('heading', { name: 'Savat' })).toBeInTheDocument()
    expect(calls.find((call) => call.path === '/api/customer/addresses' && call.method === 'POST')?.body).toMatchObject({
      clientRequestId: expect.any(String),
      name: 'Uy',
      lat: 41.2875,
      lng: 69.2041,
      addressText: "Navoiy ko'chasi 12",
      apartment: '17',
    })
    expect(calls.some((call) => call.method === 'PATCH')).toBe(false) // the first address is the default already
    expect(state.address?.name).toBe('Uy')
    expect(screen.getByText("Navoiy ko'chasi 12, xonadon 17")).toBeInTheDocument()
  })

  it('does not save an address without a point', async () => {
    const user = userEvent.setup()
    const { api, calls } = server(null)
    renderCustomer(api, { menuId: 5, groupRef: null })

    await startOrder(user)
    await user.type(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)', {}, { timeout: 3000 }), 'Uy')
    await user.click(screen.getByRole('button', { name: 'Manzilni saqlash' }))

    expect(await screen.findByText('Manzilni xaritada belgilang')).toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/customer/addresses' && call.method === 'POST')).toBe(false)
  })

  it('a group without addresses also leads to the map and an own address', async () => {
    const user = userEvent.setup()
    const { api } = server([])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)

    expect(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)', {}, { timeout: 3000 })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Hozirgi joylashuvim' })).toBeInTheDocument()
  })

  it('does not ask for the phone again once verified, and skips write access when the bot may already write', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me({ profile: { id: 9, address: null, canMessage: true, remindersEnabled: false } }),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, bank],
    })
    renderCustomer(api, { menuId: 5, groupRef })

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))

    expect(await screen.findByRole('heading', { name: 'Manzilingizni tanlang' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Telefon raqamni yuborish' })).not.toBeInTheDocument()
    expect(telegram.log).toEqual([])
  })

  it('pickup-only (19-qadam): with pickup on, the customer may skip the address and order to pick up', async () => {
    const user = userEvent.setup()
    const pickup = { text: 'Amir Temur 12', landmark: null, note: null, point: null }
    const { api, calls, state } = server(null, deliveryTerms({ mode: 'fixed', fixedFee: 5000, pickup }))
    renderCustomer(api, { menuId: 5, groupRef: null })

    await startOrder(user)
    expect(await screen.findByText("Manzil kerak emas — buyurtmani o'zingiz olib ketasiz.", {}, { timeout: 3000 })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Olib ketaman' }))

    expect(await screen.findByRole('heading', { name: 'Savat' })).toBeInTheDocument()
    expect(telegram.log).toEqual(['pending', 'requestPhoneAccess', 'requestWriteAccess']) // still asked: the bot says when it is ready
    expect(screen.getByRole('radio', { name: 'Olib ketish' })).toBeChecked()
    expect(screen.getByText('Amir Temur 12')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 30 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(calls.find((call) => call.path === '/api/customer/menus/5/orders')?.body).toMatchObject({ fulfillment: 'pickup', addressId: null })
    expect(calls.some((call) => call.path === '/api/customer/addresses' && call.method === 'POST')).toBe(false)
    expect(state.address).toBeNull()
  })

  it('without pickup the address is still required', async () => {
    const user = userEvent.setup()
    const { api } = server(null)
    renderCustomer(api, { menuId: 5, groupRef: null })

    await startOrder(user)
    expect(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)', {}, { timeout: 3000 })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Olib ketaman' })).not.toBeInTheDocument()
  })
})
