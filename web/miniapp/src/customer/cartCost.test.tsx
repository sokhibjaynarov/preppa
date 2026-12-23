import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerAddress, CustomerDeliveryTerms, CustomerOrder } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, deliveryTerms, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

// The customer pays what the cart showed: the order goes with that cost, and the server refuses another one (409 cost_changed).

type Sent = { clientRequestId?: string; comment: string | null; expected: { total: number; customerPaysDriver: boolean } | null }

const pickup = { text: 'Amir Temur 12', landmark: null, note: null, point: null }
const profile = (terms: CustomerDeliveryTerms, address: CustomerAddress = itPark) =>
  me({ cook: { ...me().cook, delivery: terms }, profile: { id: 9, address, canMessage: true, remindersEnabled: false } })

async function toCart(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

beforeEach(() => window.sessionStorage.clear())

describe('the cook changed the delivery terms while the cart was open', () => {
  /** One plov (30 000) at 5 000 for the delivery; by the time the customer confirms the cook asks 15 000. */
  function world({ termsLoad = true } = {}) {
    let refused = false
    const cost = { total: 45000, customerPaysDriver: false }
    return fakeApi({
      'GET /api/customer/me': () => {
        if (!refused) return profile(deliveryTerms())
        if (!termsLoad) throw new NetworkError()
        return profile(deliveryTerms({ fixedFee: 15000, pickup }))
      },
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark, home],
      'POST /api/customer/menus/5/orders': (body: unknown) => {
        if ((body as Sent).expected?.total === cost.total) return { order: customerOrder({ deliveryFee: 15000, total: 45000 }) }
        refused = true
        throw new ApiError(409, { code: 'cost_changed', cost })
      },
      'GET /api/customer/orders/40': customerOrder({ deliveryFee: 15000, total: 45000 }),
    })
  }
  const sent = (calls: { method: string; body?: unknown }[]) => calls.filter((call) => call.method === 'POST').map((call) => call.body as Sent)

  it('shows the new sum and orders only when the customer confirms that one', async () => {
    const user = userEvent.setup()
    const { api, calls } = world()
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 35 000 so'm" }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Yetkazish sharti o'zgardi: jami summani ko'rib, qaytadan tasdiqlang")
    expect(screen.getByText("Yetkazish: 15 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 45 000 so'm")).toBeInTheDocument()
    // What else the new terms bring: the cook offers pickup now.
    expect(screen.getByRole('radio', { name: 'Olib ketish' })).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 45 000 so'm" }))
    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(sent(calls).map((body) => body.expected)).toEqual([
      { total: 35000, customerPaysDriver: false },
      { total: 45000, customerPaysDriver: false },
    ])
    // Still the same order: a first try whose answer was lost is found by it.
    expect(sent(calls)[1]!.clientRequestId).toBe(sent(calls)[0]!.clientRequestId)
  })

  it("shows the server's own sum when the new terms do not load: the next try is not refused again", async () => {
    const user = userEvent.setup()
    const { api, calls } = world({ termsLoad: false })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 35 000 so'm" }))
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 45 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(sent(calls)).toHaveLength(2)
  })

  it('that sum is for that order only: another way of getting it is counted anew', async () => {
    const user = userEvent.setup()
    const { api } = world()
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 35 000 so'm" }))
    await screen.findByRole('button', { name: "Tasdiqlash — 45 000 so'm" })

    await user.click(screen.getByRole('radio', { name: 'Olib ketish' }))
    expect(screen.getByRole('button', { name: "Tasdiqlash — 30 000 so'm" })).toBeInTheDocument()
    await user.click(screen.getByRole('radio', { name: 'Yetkazish' }))
    expect(screen.getByRole('button', { name: "Tasdiqlash — 45 000 so'm" })).toBeInTheDocument()
  })

  it('to a taxi: the driver is paid besides, and that is agreed to as well', async () => {
    const user = userEvent.setup()
    let refused = false
    const { api, calls } = fakeApi({
      'GET /api/customer/me': () => profile(refused ? deliveryTerms({ mode: 'taxi' }) : deliveryTerms({ mode: 'free' })),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': (body: unknown) => {
        if ((body as Sent).expected?.customerPaysDriver) return { order: customerOrder({ fulfillment: 'taxi', customerPaysDriver: true }) }
        refused = true
        throw new ApiError(409, { code: 'cost_changed', cost: { total: 30000, customerPaysDriver: true } })
      },
      'GET /api/customer/orders/40': customerOrder({ fulfillment: 'taxi', customerPaysDriver: true }),
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 30 000 so'm" }))
    expect(await screen.findByText("Yetkazish taksi narxida — haydovchiga o'zingiz to'laysiz")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 30 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(sent(calls).map((body) => body.expected)).toEqual([
      { total: 30000, customerPaysDriver: false },
      { total: 30000, customerPaysDriver: true },
    ])
  })

  it('a smaller radius: the cart says how far it is and offers pickup, not only that it is refused', async () => {
    const user = userEvent.setup()
    const uy: CustomerAddress = { ...home, isDefault: true, distanceKm: 6 }
    const byKm = { mode: 'distance' as const, baseFee: 10000, perKmFee: 0, pickup }
    let refused = false
    const { api } = fakeApi({
      'GET /api/customer/me': () => profile(deliveryTerms({ ...byKm, maxRadiusKm: refused ? 5 : 7 }), uy),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [uy],
      'POST /api/customer/menus/5/orders': () => {
        refused = true
        throw new ApiError(409, { code: 'outside_radius' })
      },
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 40 000 so'm" }))

    expect(await screen.findByText('Manzilingiz oshxonadan 6,0 km uzoqda, biz 5 km gacha yetkazamiz.')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Olib ketishni tanlash' })).toBeInTheDocument()
    expect(screen.getAllByRole('alert')).toHaveLength(1)
  })
})

describe('an order that is being changed', () => {
  /** Two plovs to IT Park at 7 000: placed before the cook's terms became what they are. */
  const placed = customerOrder({ deliveryFee: 7000, total: 67000 })

  async function edit(user: ReturnType<typeof userEvent.setup>, terms: CustomerDeliveryTerms, order: CustomerOrder = placed, address: CustomerAddress = itPark) {
    const { api, calls } = fakeApi({
      'GET /api/customer/me': profile(terms, address),
      'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
      'GET /api/customer/addresses': [itPark, { ...home, distanceKm: 9 }],
      'GET /api/customer/orders/40': order,
      'PUT /api/customer/orders/40': { order },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: /Buyurtmani o'zgartirish/ }))
    await screen.findByRole('heading', { name: 'Savat' })
    return () => calls.find((call) => call.method === 'PUT')?.body as Sent
  }

  it('keeps its own delivery price while its dishes, address and way of getting it stay', async () => {
    const user = userEvent.setup()
    const body = await edit(user, deliveryTerms({ fixedFee: 15000 }))

    expect(screen.getByText("Yetkazish: 7 000 so'm")).toBeInTheDocument()
    await user.type(screen.getByLabelText(/Izoh/), 'Piyozsiz')
    await user.click(await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 67 000 so'm" }))

    await screen.findByText('Buyurtmangiz qabul qilindi')
    expect(body()).toMatchObject({ comment: 'Piyozsiz', expected: { total: 67000, customerPaysDriver: false } })
  })

  it("is counted by today's terms once it goes elsewhere", async () => {
    const user = userEvent.setup()
    await edit(user, deliveryTerms({ fixedFee: 15000 }))

    await user.click(await screen.findByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^Uy, 4-qavat/ }))
    expect(await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 75 000 so'm" })).toBeInTheDocument()

    // Back at its own address the order costs what it did.
    await user.click(await screen.findByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^IT Park/ }))
    expect(await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 67 000 so'm" })).toBeInTheDocument()
  })

  it('to an address the cook delivers to no more: the comment can still be changed', async () => {
    const user = userEvent.setup()
    const far = customerOrder({
      addressId: 30, addressName: 'Uy', address: { ...placed.address, kind: 'personal', name: 'Uy' }, deliveryKm: 9, deliveryFee: 28000, total: 88000,
    })
    const body = await edit(user, deliveryTerms({ mode: 'distance', baseFee: 10000, perKmFee: 2000, maxRadiusKm: 5 }), far)

    expect(screen.queryByText('Yetkazib bera olmaymiz')).not.toBeInTheDocument()
    expect(screen.getByText("Yetkazish: 9,0 km · 28 000 so'm")).toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 88 000 so'm" }))
    await screen.findByText('Buyurtmangiz qabul qilindi')
    expect(body().expected).toEqual({ total: 88000, customerPaysDriver: false })
  })

  it('that did not load shows no other address and no sum in its place, and cannot be saved', async () => {
    const user = userEvent.setup()
    // The cart outlives a reload of the app; the order it changes goes to "Uy", not to the usual IT Park.
    sessionStorage.setItem(
      'preppa.cart.42.5',
      JSON.stringify({ lines: { 11: 2 }, comment: '', paymentMethod: 'cash', clientRequestId: null, editingOrderId: 40, orderVersion: 'v1', original: { 11: 2 }, addressId: null }),
    )
    let online = false
    const { api } = fakeApi({
      'GET /api/customer/me': profile(deliveryTerms()),
      'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
      'GET /api/customer/addresses': [itPark, home],
      'GET /api/customer/orders/40': () => {
        if (!online) throw new NetworkError()
        return customerOrder({ addressId: 30, addressName: 'Uy', address: { ...placed.address, kind: 'personal', name: 'Uy', floor: '4' } })
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: /Buyurtmani o'zgartirish/ }))
    await screen.findByRole('heading', { name: 'Savat' })

    const problem = await screen.findByRole('alert')
    expect(problem).toHaveTextContent("Server bilan aloqa yo'q")
    expect(screen.queryByText(/IT Park/)).not.toBeInTheDocument()
    expect(screen.queryByText(/^Jami/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /O'zgarishlarni saqlash/ })).not.toBeInTheDocument()

    online = true
    await user.click(within(problem).getByRole('button', { name: 'Qaytadan urinish' }))
    expect(await screen.findByText('Uy, 4-qavat')).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 65 000 so'm" })).toBeInTheDocument()
  })
})
