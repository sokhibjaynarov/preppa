import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerMenu, CustomerOrder, CustomerPlacedOrder } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { customerKeys } from './queries.ts'

type Body = { clientRequestId: string; items: { menuItemId: number; qty: number }[]; paymentMethod: string; comment: string | null }

async function toCart(user: ReturnType<typeof userEvent.setup>, plov = 2) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  for (let i = 1; i < plov; i++) await user.click(screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

describe('customer order', () => {
  it('places the order with the comment and payment method, then shows it', async () => {
    const user = userEvent.setup()
    const placed: CustomerPlacedOrder = { order: customerOrder({ comment: 'Piyozsiz' }) }
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me({ cook: { ...me().cook, card: { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' } } }),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': placed,
      'GET /api/customer/orders/40': placed.order,
    })
    renderCustomer(api)

    await toCart(user)
    expect(screen.getByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()
    await user.type(screen.getByLabelText(/Izoh/), 'Piyozsiz')
    await user.click(screen.getByRole('radio', { name: 'Karta' }))
    // Owner, 2026-12-07: no credit, only cash and card.
    expect(within(screen.getByRole('radiogroup', { name: "To'lov" })).getAllByRole('radio').map((radio) => (radio as HTMLInputElement).value)).toEqual(['cash', 'card'])
    await user.click(await screen.findByRole('button', { name: "Tasdiqlash — 65 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    const body = calls.find((call) => call.method === 'POST')!.body as Body
    expect(body).toEqual({
      clientRequestId: expect.any(String), items: [{ menuItemId: 11, qty: 2 }], paymentMethod: 'card', comment: 'Piyozsiz', addressId: 3, group: null, webCart: null,
      fulfillment: 'delivery', expected: { total: 65000, customerPaysDriver: false },
    })
    const steps = screen.getByRole('list', { name: 'Buyurtma holati' })
    // The check circles are icons: the state is said in text too.
    expect(within(steps).getByText('Qabul qilindi').closest('li')).toHaveTextContent(/^Bajarildi: Qabul qilindi$/)
    expect(within(steps).getByText('Yetkazildi').closest('li')).toHaveTextContent(/^Bajarilmagan: .*Yetkazildi$/)
  })

  it('a retry after a lost answer sends the same client_request_id', async () => {
    const user = userEvent.setup()
    let attempt = 0
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': () => {
        attempt += 1
        if (attempt === 1) throw new NetworkError()
        return { order: customerOrder() }
      },
      'GET /api/customer/orders/40': customerOrder(),
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
    await user.click(await screen.findByRole('button', { name: 'Qaytadan urinish' }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    const ids = calls.filter((call) => call.method === 'POST').map((call) => (call.body as Body).clientRequestId)
    expect(ids).toHaveLength(2)
    expect(ids[0]).toBe(ids[1])
  })

  it('a cart changed after a lost answer is sent under the same client_request_id: the server names the order that exists', async () => {
    const user = userEvent.setup()
    const existing = customerOrder({ id: 77 })
    let attempt = 0
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': () => {
        attempt += 1
        if (attempt === 1) throw new NetworkError()
        throw new ApiError(409, { code: 'already_ordered', existingOrderId: 77 })
      },
      'GET /api/customer/orders/77': existing,
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
    await screen.findByRole('button', { name: 'Qaytadan urinish' })
    await user.click(screen.getByRole('button', { name: "Taomlarni o'zgartirish" }))
    await user.click(await screen.findByRole('button', { name: "Salat: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))

    // Not "accepted": the order that was really made, without the salad, to be changed there.
    expect(await screen.findByText("Bu menyuga buyurtmangiz bor — uni o'zgartirishingiz mumkin")).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: "Buyurtmani o'zgartirish — 60 000 so'm" })).toBeInTheDocument()
    const bodies = calls.filter((call) => call.method === 'POST').map((call) => call.body as Body)
    expect(bodies.map((body) => body.items.length)).toEqual([1, 2])
    expect(bodies[1]!.clientRequestId).toBe(bodies[0]!.clientRequestId)
  })

  it('takes a new client_request_id when the old one belongs to an order cancelled since (409 request_id_in_use)', async () => {
    const user = userEvent.setup()
    let attempt = 0
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': () => {
        attempt += 1
        if (attempt === 1) throw new ApiError(409, { code: 'request_id_in_use' })
        return { order: customerOrder() }
      },
      'GET /api/customer/orders/40': customerOrder(),
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Avvalgi buyurtma bekor qilingan. Yangisini berish uchun qaytadan bosing')
    await user.click(screen.getByRole('button', { name: /Tasdiqlash/ }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    const ids = calls.filter((call) => call.method === 'POST').map((call) => (call.body as Body).clientRequestId)
    expect(ids).toHaveLength(2)
    expect(ids[1]).not.toBe(ids[0])
  })

  it('a second order for the menu opens the existing order for editing instead (409 already_ordered)', async () => {
    const user = userEvent.setup()
    const existing = customerOrder({ id: 77, items: [{ menuItemId: 12, dishId: 2, name: 'Salat', qty: 1, unitPrice: 12000, lineTotal: 12000 }] })
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': () => {
        throw new ApiError(409, { code: 'already_ordered', existingOrderId: 77 })
      },
      'GET /api/customer/orders/77': existing,
      'PUT /api/customer/orders/77': { order: existing },
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))

    expect(await screen.findByText("Bu menyuga buyurtmangiz bor — uni o'zgartirishingiz mumkin")).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: "Buyurtmani o'zgartirish — 12 000 so'm" })).toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Salat soni' })).toHaveTextContent('1')

    await user.click(screen.getByRole('button', { name: "Salat: bittaga ko'paytirish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtmani o'zgartirish/ }))
    await user.click(await screen.findByRole('button', { name: /O'zgarishlarni saqlash/ }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1) // no second order
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      items: [{ menuItemId: 12, qty: 2 }], paymentMethod: 'cash', comment: null, addressId: null, group: null, fulfillment: 'delivery',
      expected: { total: 29000, customerPaysDriver: false },
    })
  })

  describe('the order that is there already can be changed no more: nothing says it can', () => {
    const notice = "Bu menyuga buyurtmangiz bor — uni o'zgartirishingiz mumkin"

    /** The customer sends a second order, and the menu opens with the first one. */
    const orderAgain = async (state: { menu: CustomerMenu; order: CustomerOrder }) => {
      const user = userEvent.setup()
      const { api } = fakeApi({
        'GET /api/customer/me': me(),
        'GET /api/customer/menus/5': () => state.menu,
        'GET /api/customer/addresses': [itPark],
        'POST /api/customer/menus/5/orders': () => {
          throw new ApiError(409, { code: 'already_ordered', existingOrderId: 77 })
        },
        'GET /api/customer/orders/77': () => state.order,
      })
      const { client } = renderCustomer(api)
      await toCart(user)
      await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
      return client
    }

    it('the deadline passes while the menu is open', async () => {
      const state = { menu: customerMenu(), order: customerOrder({ id: 77 }) }
      const client = await orderAgain(state)
      expect(await screen.findByText(notice)).toBeInTheDocument()

      state.menu = customerMenu({ acceptingOrders: false, status: 'closed' })
      await client.refetchQueries({ queryKey: customerKeys.menu(5) })

      expect(await screen.findByText('Qabul yopildi')).toBeInTheDocument()
      expect(screen.queryByText(notice)).not.toBeInTheDocument()
      // The order was last read while it could still be changed.
      expect(screen.getByText("Bu menyuga buyurtmangiz bor, uni endi o'zgartirib bo'lmaydi.")).toBeInTheDocument()
    })

    it('its receipt was accepted', async () => {
      await orderAgain({ menu: customerMenu(), order: customerOrder({ id: 77, editable: false }) })

      expect(await screen.findByText("Bu menyuga buyurtmangiz bor, uni endi o'zgartirib bo'lmaydi.")).toBeInTheDocument()
      expect(screen.queryByText(notice)).not.toBeInTheDocument()
    })
  })

  describe('the order was changed elsewhere since the cart was filled from it (409 order_changed)', () => {
    const opened = customerOrder({ version: 'v1' })
    // The cook took one plov off and added a salad.
    const changed = customerOrder({
      version: 'v2',
      items: [
        { menuItemId: 11, dishId: 1, name: 'Plov', qty: 1, unitPrice: 30000, lineTotal: 30000 },
        { menuItemId: 12, dishId: 2, name: 'Salat', qty: 1, unitPrice: 12000, lineTotal: 12000 },
      ],
      subtotal: 42000,
      total: 47000,
    })

    /** The customer makes it three plovs, the order changes, they save. */
    const editMeanwhile = async (user: ReturnType<typeof userEvent.setup>, reload: 'loads' | 'fails') => {
      let stored = opened
      let refused = false
      const { api, calls } = fakeApi({
        'GET /api/customer/me': me(),
        'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
        'GET /api/customer/addresses': [itPark],
        'GET /api/customer/orders/40': () => {
          if (refused && reload === 'fails') throw new NetworkError()
          return stored
        },
        'PUT /api/customer/orders/40': (body: unknown) => {
          if ((body as { expectedVersion?: string }).expectedVersion === stored.version) return { order: stored }
          refused = true
          throw new ApiError(409, { code: 'order_changed' })
        },
      })
      renderCustomer(api)
      await user.click(await screen.findByRole('button', { name: "Plov: bittaga ko'paytirish" }))
      await user.click(screen.getByRole('button', { name: /Buyurtmani o'zgartirish/ }))
      const save = await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 95 000 so'm" })
      stored = changed
      await user.click(save)
      expect(await screen.findByRole('alert')).toHaveTextContent("Buyurtma siz ochganingizdan keyin o'zgargan")
      return calls
    }

    it('shows the order as it is now, and the next save is an edit of that one', async () => {
      const user = userEvent.setup()
      const calls = await editMeanwhile(user, 'loads')

      await user.click(await screen.findByRole('button', { name: "O'zgarishlarni saqlash — 47 000 so'm" }))

      expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
      const edits = calls.filter((call) => call.method === 'PUT').map((call) => call.body as Body & { expectedVersion: string })
      expect(edits.map((edit) => edit.expectedVersion)).toEqual(['v1', 'v2'])
      expect(edits[1]!.items).toEqual([{ menuItemId: 11, qty: 1 }, { menuItemId: 12, qty: 1 }])
    })

    it('keeps the cart as typed when the order could not be loaded again', async () => {
      await editMeanwhile(userEvent.setup(), 'fails')

      expect(screen.getByRole('button', { name: "O'zgarishlarni saqlash — 95 000 so'm" })).toBeEnabled()
    })
  })

  it('marks the dish whose portions ran out (409 sold_out); the menu says how many are left now', async () => {
    const user = userEvent.setup()
    let remaining = 3
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': () => customerMenu({ items: customerMenu().items.map((item) => (item.id === 11 ? { ...item, remaining } : item)) }),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': () => {
        remaining = 1
        throw new ApiError(409, { code: 'sold_out', menuItemIds: [11] })
      },
    })
    const { client } = renderCustomer(api)
    // As in the app: the menu's screen does not read again by itself when the customer goes back to it.
    client.setDefaultOptions({ queries: { ...client.getDefaultOptions().queries, staleTime: 5_000 } })

    await toCart(user)
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))

    expect(await screen.findByText(/porsiya yetmadi/)).toBeInTheDocument()
    expect(screen.getByRole('alert')).toHaveTextContent('Porsiya yetmadi')
    await user.click(screen.getByRole('button', { name: "Taomlarni o'zgartirish" }))
    expect(await screen.findByText('1 ta qoldi')).toBeInTheDocument()
  })

  const cancelled = customerOrder({ status: 'cancelled', editable: false })
  /** The order's screen, its cancel pressed; `answer` is the server's: it changes the order and answers, or does not. */
  const pressCancel = async (answer: (set: (order: CustomerOrder | Error) => void) => unknown) => {
    const user = userEvent.setup()
    let stored: CustomerOrder | Error = customerOrder()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
      'GET /api/customer/orders/40': () => {
        if (stored instanceof Error) throw stored
        return stored
      },
      'POST /api/customer/orders/40/cancel': () => answer((order) => { stored = order }),
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Buyurtmamni ko'rish" }))
    await user.click(await screen.findByRole('button', { name: 'Buyurtmani bekor qilish' }))
    expect(calls.filter((call) => call.method === 'POST')).toEqual([])
    await user.click(screen.getByRole('button', { name: 'Ha, bekor qilish' }))
  }

  it('shows the order and lets the customer cancel it before the deadline', async () => {
    await pressCancel((set) => {
      set(cancelled)
      return { order: cancelled }
    })

    expect(await screen.findByText('Bekor qilingan')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Buyurtmani bekor qilish' })).not.toBeInTheDocument()
  })

  it('a cancelled order is shown from the answer, also when it cannot be read again', async () => {
    await pressCancel((set) => {
      set(new NetworkError())
      return { order: cancelled }
    })

    expect(await screen.findByText('Bekor qilingan')).toBeInTheDocument()
  })

  it('a cancel whose answer was lost: the order is shown cancelled, and nothing asks to try once more', async () => {
    await pressCancel((set) => {
      set(cancelled)
      throw new NetworkError()
    })

    expect(await screen.findByText('Bekor qilingan')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Buyurtmani bekor qilish' })).not.toBeInTheDocument()
  })

  it('a cancel that did not reach the server says so, and may be pressed again', async () => {
    await pressCancel(() => {
      throw new NetworkError()
    })

    expect(await screen.findByRole('alert')).toHaveTextContent('Internet')
    expect(screen.getByRole('button', { name: /bekor qilish/i })).toBeEnabled()
  })

  it('a cancel after the deadline: the order can no longer be changed, and the screen says why', async () => {
    await pressCancel((set) => {
      set(customerOrder({ editable: false }))
      throw new ApiError(409, { code: 'deadline_passed' })
    })

    await waitFor(() => expect(screen.queryByRole('button', { name: /bekor qilish/i })).not.toBeInTheDocument())
    expect(screen.getByRole('alert')).toHaveTextContent("Qabul vaqti o'tib ketgan")
    expect(screen.queryByRole('button', { name: "Buyurtmani o'zgartirish" })).not.toBeInTheDocument()
  })

  it("cook preview: the menu is read-only, no order, no onboarding, no customer writes", async () => {
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me({ isPreview: true, profile: null, phoneVerified: false }),
      'GET /api/customer/menus/5': customerMenu(),
    })
    renderCustomer(api, {}, { preview: true })

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.getByText("Mijoz ko'rinishi: faqat ko'rish uchun, buyurtma berilmaydi")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /ko'paytirish|qo'shish/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Buyurtma berish/ })).not.toBeInTheDocument()

    await userEvent.setup().click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    expect(await screen.findByText("Mijoz ko'rinishida buyurtmalar ko'rsatilmaydi")).toBeInTheDocument()
    expect(calls.every((call) => call.method === 'GET' && !call.path.startsWith('/api/customer/orders') && call.path !== '/api/customer/balance')).toBe(true)
  })

  it("shows the order's own copy of the address, not the address as it is now", async () => {
    const order = customerOrder({
      addressId: 30,
      addressName: 'Uy',
      address: {
        kind: 'personal',
        name: 'Uy',
        lat: 41.2875,
        lng: 69.2041,
        addressText: "Navoiy ko'chasi 12",
        entrance: '2',
        floor: '4',
        apartment: '17',
        landmark: 'Makro yonida',
        note: "Qo'ng'iroq qiling",
      },
    })
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [order], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      'GET /api/customer/orders/40': order,
    })
    renderCustomer(api, { page: 'orders' })

    const row = await screen.findByRole('button', { name: /Plov × 2/ })
    expect(row).toHaveTextContent('Uy')
    await userEvent.setup().click(row)

    expect(await screen.findByText('Manzil: Uy')).toBeInTheDocument()
    expect(screen.getByText("Navoiy ko'chasi 12, kirish 2, 4-qavat, xonadon 17, mo'ljal: Makro yonida")).toBeInTheDocument()
    expect(screen.getByText("Qo'ng'iroq qiling")).toBeInTheDocument()
  })
})
