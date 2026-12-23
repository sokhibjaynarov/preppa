import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { Address, MenuOrders, Order, PersonalAddress } from '../api/types.ts'
import { cookTerms, menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const order: Order = {
  id: 31,
  menuId: 5,
  customerId: 21,
  customerName: 'Dilnoza',
  customerPhone: '+998901112233',
  addressId: 3,
  addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
  status: 'accepted',
  items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }],
  subtotal: 60000,
  deliveryFee: 5000,
  discount: 0,
  total: 65000,
  paymentMethod: 'cash',
  paidStatus: 'unpaid',
  comment: 'Piyozsiz',
  createdAt: '2026-12-05T04:00:00Z',
  paid: 0,
  fulfillment: 'delivery',
  deliveryKm: null,
  customerPaysDriver: false,
  readyAt: null,
}

const orders: MenuOrders = {
  orders: [order],
  dishes: [{ menuItemId: 11, name: 'Plov', qty: 2 }],
  addresses: [{ addressId: 3, name: 'IT Park', orders: 1, total: 65000 }],
}

const blank = { addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null }
const itPark: Address = { id: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, ...blank, contactName: null, contactPhone: null, active: true }
const home: PersonalAddress = { id: 30, cookCustomerId: 21, name: 'Uy', lat: 41.2875, lng: 69.2041, ...blank, addressText: "Navoiy ko'chasi 12", active: true }

const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })

describe('Orders (Buyurtmalar)', () => {
  afterEach(() => {
    vi.useRealTimers()
  })

  it('lists orders with kitchen totals per dish and per address', async () => {
    const { api } = fakeApi({ 'GET /api/cook/today': today({ menu: open }), 'GET /api/cook/menus/5/orders': orders })

    renderCook(api, { name: 'orders' })

    expect(await screen.findByText('Dilnoza')).toBeInTheDocument()
    expect(screen.getByText('Plov × 2')).toBeInTheDocument()
    expect(screen.getByText("IT Park: 1 ta, 65 000 so'm")).toBeInTheDocument()
    expect(screen.getByText('Piyozsiz')).toBeInTheDocument()
  })

  it('shows each order\'s progress as a status pill (Qabul qilindi, Tayyorlanmoqda, Yo\'lda, Yetkazildi)', async () => {
    const mk = (id: number, status: Order['status']): Order => ({ ...order, id, customerName: `Mijoz ${id}`, status })
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/menus/5/orders': { ...orders, orders: [mk(1, 'accepted'), mk(2, 'preparing'), mk(3, 'on_the_way'), mk(4, 'delivered'), mk(5, 'cancelled')] },
    })

    renderCook(api, { name: 'orders' })

    const row = async (name: string) => (await screen.findByText(name)).closest('li') as HTMLElement
    expect(within(await row('Mijoz 1')).getByText('Qabul qilindi')).toBeInTheDocument()
    expect(within(await row('Mijoz 2')).getByText('Tayyorlanmoqda')).toBeInTheDocument()
    expect(within(await row('Mijoz 3')).getByText("Yo'lda")).toBeInTheDocument()
    expect(within(await row('Mijoz 4')).getByText('Yetkazildi')).toBeInTheDocument()
    // A cancelled order keeps its single "Bekor qilingan" pill.
    expect(within(await row('Mijoz 5')).getAllByText('Bekor qilingan')).toHaveLength(1)
  })

  it('counts the orders and their total at the top, leaving cancelled ones out', async () => {
    const cancelled: Order = { ...order, id: 32, customerName: 'Bobur', status: 'cancelled', total: 30000 }
    const second: Order = { ...order, id: 33, customerName: 'Aziz', total: 40000 }
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/menus/5/orders': { ...orders, orders: [order, cancelled, second] },
    })

    renderCook(api, { name: 'orders' })

    expect((await screen.findByText('buyurtma')).closest('div')).toHaveTextContent('2')
    expect(screen.getByText("so'm jami").closest('div')).toHaveTextContent('105 000')
  })

  it.each([
    ['the tab', { name: 'orders' }],
    ['a menu', { name: 'orders', menuId: 5 }],
  ] as const)('opened from %s, says that the orders are loading until they are here', async (_, route) => {
    let answer: (orders: MenuOrders) => void = () => {}
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/menus/5': open,
      'GET /api/cook/menus/5/orders': () => new Promise((resolve) => { answer = resolve }),
    })
    renderCook(api, route)

    expect(await screen.findByText('Qabul ochiq')).toBeInTheDocument()
    expect(screen.getByText('Yuklanmoqda…')).toBeInTheDocument()

    await act(async () => answer({ orders: [], dishes: [], addresses: [] }))
    expect(await screen.findByText("Hali buyurtma yo'q")).toBeInTheDocument()
    expect(screen.queryByText('Yuklanmoqda…')).not.toBeInTheDocument()
  })

  it('without a menu says so, not that something is loading', async () => {
    const { api } = fakeApi({ 'GET /api/cook/today': today() })
    renderCook(api, { name: 'orders' })

    expect(await screen.findByText("Bugun menyu yo'q")).toBeInTheDocument()
    expect(screen.queryByText('Yuklanmoqda…')).not.toBeInTheDocument()
  })

  it('refreshes the live list every 10 seconds', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const { api, calls } = fakeApi({ 'GET /api/cook/today': today({ menu: open }), 'GET /api/cook/menus/5/orders': orders })

    renderCook(api, { name: 'orders' })
    await screen.findByText('Dilnoza')
    const before = calls.filter((call) => call.path === '/api/cook/menus/5/orders').length
    await act(() => vi.advanceTimersByTimeAsync(10_000))

    expect(calls.filter((call) => call.path === '/api/cook/menus/5/orders').length).toBeGreaterThan(before)
  })

  it('adds a phone order for a customer', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 21, userId: 1, firstName: 'Dilnoza', phone: '+998901112233', addressId: 3, managedByCook: false }],
      'GET /api/cook/customers/21/addresses': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'POST /api/cook/menus/5/orders': { order },
      'GET /api/cook/menus/5/orders': orders,
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await user.clear(screen.getByLabelText('Plov soni'))
    await user.type(screen.getByLabelText('Plov soni'), '2')
    await user.type(screen.getByLabelText('Izoh'), 'Piyozsiz')
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

    const body = calls.find((call) => call.path === '/api/cook/menus/5/orders' && call.method === 'POST')?.body as Record<string, unknown>
    expect(body).toMatchObject({ cookCustomerId: 21, addressId: 3, items: [{ menuItemId: 11, qty: 2 }], paymentMethod: 'cash', comment: 'Piyozsiz' })
    expect(body.clientRequestId).toMatch(/^[0-9a-f-]{36}$/)
  })

  it("adds a phone customer's address without a map point and orders to it (Q3)", async () => {
    const user = userEvent.setup()
    const personal: PersonalAddress[] = []
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 22, userId: 2, firstName: 'Jasur', phone: '+998902223344', addressId: null, managedByCook: true }],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/22/addresses': () => personal,
      'POST /api/cook/customers/22/addresses': (body: unknown) => {
        const created = { ...(body as PersonalAddress), id: 40, cookCustomerId: 22, active: true }
        personal.push(created)
        return created
      },
      'POST /api/cook/menus/5/orders': { order },
      'GET /api/cook/menus/5/orders': orders,
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await user.click(await screen.findByRole('button', { name: "Mijozga manzil qo'shish" }))
    await user.type(screen.getByLabelText('Nomi'), 'Uy')
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), 'Chilonzor 9-kvartal, 14-uy')
    await user.click(screen.getByRole('button', { name: 'Manzilni saqlash' }))

    expect(calls.find((call) => call.path === '/api/cook/customers/22/addresses' && call.method === 'POST')?.body).toMatchObject({
      name: 'Uy', addressText: 'Chilonzor 9-kvartal, 14-uy', lat: null, lng: null,
    })
    await vi.waitFor(() => expect(screen.getByLabelText('Manzil')).toHaveValue('40'))
    await user.clear(screen.getByLabelText('Plov soni'))
    await user.type(screen.getByLabelText('Plov soni'), '1')
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))
    expect(calls.find((call) => call.path === '/api/cook/menus/5/orders' && call.method === 'POST')?.body).toMatchObject({ cookCustomerId: 22, addressId: 40 })
  })

  it("offers a Telegram customer's own addresses, which only the customer adds (plan decision 6)", async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 21, userId: 1, firstName: 'Dilnoza', phone: null, addressId: 30, managedByCook: false }],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [home],
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')

    expect(await screen.findByRole('option', { name: "Uy · Navoiy ko'chasi 12" })).toBeInTheDocument()
    expect(screen.getByLabelText('Manzil')).toHaveValue('30')
    expect(screen.queryByRole('button', { name: "Mijozga manzil qo'shish" })).not.toBeInTheDocument()
  })

  it('adds a new phone customer from the order form', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
      'POST /api/cook/customers': { id: 22, userId: 2, firstName: 'Jasur', phone: '+998902223344', addressId: null, managedByCook: true },
      'GET /api/cook/customers/22/addresses': [],
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.click(await screen.findByRole('button', { name: 'Yangi mijoz' }))
    await user.type(screen.getByLabelText('Ism'), 'Jasur')
    await user.type(screen.getByLabelText('Telefon'), '90 222 33 44')
    await user.click(screen.getByRole('button', { name: "Mijozni qo'shish" }))

    expect(calls.find((call) => call.path === '/api/cook/customers' && call.method === 'POST')?.body).toEqual({ name: 'Jasur', phone: '90 222 33 44', addressId: null })
    expect(await screen.findByLabelText('Mijoz')).toHaveValue('22')
  })

  it('a second order for the same customer opens the existing one (409)', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 21, userId: 1, firstName: 'Dilnoza', phone: null, addressId: 3 }],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
      'POST /api/cook/menus/5/orders': () => {
        throw new ApiError(409, { code: 'already_ordered', existingOrderId: 31 })
      },
      'GET /api/cook/menus/5/orders': orders,
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await user.clear(screen.getByLabelText('Plov soni'))
    await user.type(screen.getByLabelText('Plov soni'), '1')
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Buyurtma #31' })).toBeInTheDocument()
    expect(await screen.findByText('Bu mijozning buyurtmasi bor — uni tahrirlang')).toHaveAttribute('role', 'status')
  })

  describe('somebody else changed the order while its form was open (409 order_changed)', () => {
    const opened: Order = { ...order, version: 'v1' }
    // The customer made it four plovs and changed the comment.
    const changed: Order = {
      ...order,
      version: 'v2',
      items: [{ menuItemId: 11, name: 'Plov', qty: 4, unitPrice: 30000, lineTotal: 120000 }],
      subtotal: 120000,
      total: 125000,
      comment: 'Achchiqsiz',
    }

    /** The cook types three plovs, the order changes (the open screen has already polled it), the cook saves. */
    const editMeanwhile = async (user: ReturnType<typeof userEvent.setup>, reload: 'loads' | 'fails') => {
      let stored = opened
      let refused = false
      const { api, calls } = fakeApi({
        'GET /api/cook/menus/5': open,
        'GET /api/cook/customers': [],
        'GET /api/cook/customers/21/addresses': [],
        'GET /api/cook/addresses': [itPark],
        'GET /api/cook/delivery': cookTerms(),
        'GET /api/cook/menus/5/orders': () => {
          if (refused && reload === 'fails') throw new NetworkError()
          return { ...orders, orders: [stored] }
        },
        'PUT /api/cook/orders/31': (body: unknown) => {
          if ((body as { expectedVersion?: string }).expectedVersion === stored.version) return { order: stored }
          refused = true
          throw new ApiError(409, { code: 'order_changed' })
        },
      })
      renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
      const plov = await screen.findByLabelText('Plov soni')
      await user.clear(plov)
      await user.type(plov, '3')
      stored = changed
      const polls = () => calls.filter((call) => call.path === '/api/cook/menus/5/orders').length
      const before = polls()
      await act(() => vi.advanceTimersByTimeAsync(10_000))
      expect(polls()).toBeGreaterThan(before)
      expect(screen.getByLabelText('Plov soni')).toHaveValue('3') // a poll never takes away what is being typed
      await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))
      expect((await screen.findByText(/Buyurtma siz ochganingizdan keyin o'zgargan/)).closest('[role="alert"]')).not.toBeNull()
      return calls
    }

    beforeEach(() => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
    })

    it('starts again from the order as it is, says why, and the next save is an edit of that one', async () => {
      const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
      const calls = await editMeanwhile(user, 'loads')

      expect(screen.getByLabelText('Plov soni')).toHaveValue('4')
      expect(screen.getByLabelText('Izoh')).toHaveValue('Achchiqsiz')
      await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

      const edits = () => calls.filter((call) => call.method === 'PUT').map((call) => call.body as { expectedVersion: string; items: unknown })
      await vi.waitFor(() => expect(edits()).toHaveLength(2))
      expect(edits().map((edit) => edit.expectedVersion)).toEqual(['v1', 'v2'])
      expect(edits()[1]!.items).toEqual([{ menuItemId: 11, qty: 4 }])
    })

    it('keeps what was typed when the order could not be loaded again', async () => {
      const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
      await editMeanwhile(user, 'fails')

      expect(screen.getByLabelText('Plov soni')).toHaveValue('3')
      expect(screen.getByRole('button', { name: 'Buyurtmani saqlash' })).toBeEnabled()
    })
  })

  it('takes a new request id when the old one belongs to an order cancelled since (409 request_id_in_use)', async () => {
    const user = userEvent.setup()
    let attempt = 0
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 21, userId: 1, firstName: 'Dilnoza', phone: null, addressId: 3 }],
      'GET /api/cook/customers/21/addresses': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'POST /api/cook/menus/5/orders': () => {
        attempt += 1
        if (attempt === 1) throw new ApiError(409, { code: 'request_id_in_use' })
        return { order }
      },
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await user.clear(screen.getByLabelText('Plov soni'))
    await user.type(screen.getByLabelText('Plov soni'), '1')
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Avvalgi buyurtma bekor qilingan. Yangisini berish uchun qaytadan bosing')
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

    const posts = () => calls.filter((call) => call.method === 'POST').map((call) => (call.body as { clientRequestId: string }).clientRequestId)
    await vi.waitFor(() => expect(posts()).toHaveLength(2))
    expect(posts()[1]).not.toBe(posts()[0])
  })

  it('offers only cash and card (owner, 2026-12-07: no credit)', async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [{ id: 21, userId: 1, firstName: 'Dilnoza', phone: null, addressId: 3 }],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
    })

    renderCook(api, { name: 'order-new', menuId: 5 })
    const method = await screen.findByLabelText("To'lov")
    expect(within(method).getAllByRole('option').map((option) => (option as HTMLOptionElement).value)).toEqual(['cash', 'card'])
  })

  it("opens a menu's orders from the menu screen, not only today's (review #5)", async () => {
    const user = userEvent.setup()
    const tomorrow = menu({ id: 6, status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/6': tomorrow,
      'GET /api/cook/groups': [],
      'GET /api/cook/dishes': [],
      'GET /api/cook/menus/6/orders': { ...orders, orders: [{ ...order, menuId: 6 }] },
    })

    renderCook(api, { name: 'menu', id: 6 })
    await user.click(await screen.findByRole('button', { name: 'Shu menyu buyurtmalari' }))

    expect(await screen.findByText('Dilnoza')).toBeInTheDocument()
    // "Bugun" loads only for the day switcher (unmocked here): the menu's own orders show regardless.
    expect(calls.some((call) => call.path === '/api/cook/menus/6/orders')).toBe(true)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Buyurtma qo'shish" }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Yangi buyurtma' })).toBeInTheDocument()
  })

  it('cancels an order', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/menus/5/orders': orders,
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
      'POST /api/cook/orders/31/cancel': { order: { ...order, status: 'cancelled' }, refunded: 0 },
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    await user.click(await screen.findByRole('button', { name: 'Buyurtmani bekor qilish' }))
    expect(screen.queryByText(/mijozga qaytariladi/)).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Ha, bekor qilish' }))

    expect(calls.some((call) => call.path === '/api/cook/orders/31/cancel')).toBe(true)
  })

  it('cancelling before the close an order whose card receipt the cook accepted says what goes back (step 16)', async () => {
    const user = userEvent.setup()
    // Accepted before the close: paid, nothing in the ledger yet (paid 0), the receipt's amount goes back on a cancel.
    const accepted = { ...order, paymentMethod: 'card' as const, paidStatus: 'paid' as const, paid: 0, receipt: 'confirmed' as const, receiptPaid: 65000 }
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/menus/5/orders': { ...orders, orders: [accepted] },
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
      'POST /api/cook/orders/31/cancel': { order: { ...accepted, status: 'cancelled', paidStatus: 'unpaid', receiptPaid: 0 }, refunded: 65000 },
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    await user.click(await screen.findByRole('button', { name: 'Buyurtmani bekor qilish' }))
    expect(screen.getByText("65 000 so'm mijozga qaytariladi.")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Ha, bekor qilish' }))

    expect(calls.some((call) => call.path === '/api/cook/orders/31/cancel')).toBe(true)
  })

  it('cancelling a paid order after the close says what goes back to the customer (no credit)', async () => {
    const user = userEvent.setup()
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
    const paid = { ...order, paidStatus: 'paid' as const, paid: 65000 }
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': { ...orders, orders: [paid] },
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [],
      'POST /api/cook/orders/31/cancel': { order: { ...paid, status: 'cancelled', paid: 0 }, refunded: 65000 },
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    await user.click(await screen.findByRole('button', { name: 'Buyurtmani bekor qilish' }))
    expect(screen.getByText("65 000 so'm mijozga qaytariladi.")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Ha, bekor qilish' }))

    expect(calls.some((call) => call.path === '/api/cook/orders/31/cancel')).toBe(true)
  })

  it('making a paid order smaller after the close asks first: the excess goes back to the customer', async () => {
    const user = userEvent.setup()
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
    const paid = { ...order, paidStatus: 'paid' as const, paid: 65000 }
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': { ...orders, orders: [paid] },
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [],
      'PUT /api/cook/orders/31': { order: { ...paid, total: 35000, paid: 35000 }, refunded: 30000 },
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    const plov = await screen.findByLabelText(/Plov/)
    await user.clear(plov)
    await user.type(plov, '1')
    expect(screen.getByText("Farq: −30 000 so'm")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

    // Not saved yet: the cook confirms the refund first.
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)
    const ask = screen.getByRole('group', { name: 'Buyurtmani saqlash' })
    expect(ask).toHaveTextContent("30 000 so'm mijozga qaytariladi.")
    await user.click(screen.getByRole('button', { name: 'Ha, saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ items: [{ menuItemId: 11, qty: 1 }] })
  })

  it('making an unpaid order smaller after the close saves at once (nothing to give back)', async () => {
    const user = userEvent.setup()
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': orders,
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [],
      'PUT /api/cook/orders/31': { order: { ...order, total: 35000 }, refunded: 0 },
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    const plov = await screen.findByLabelText(/Plov/)
    await user.clear(plov)
    await user.type(plov, '1')
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

    expect(calls.some((call) => call.method === 'PUT')).toBe(true)
    expect(screen.queryByText(/mijozga qaytariladi/)).not.toBeInTheDocument()
  })

  it('edits an order after the close: the address is locked and the difference is shown (step 10)', async () => {
    const user = userEvent.setup()
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': orders,
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [],
      'PUT /api/cook/orders/31': { order: { ...order, total: 95000 } },
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    expect(await screen.findByLabelText('Manzil')).toBeDisabled()
    expect(screen.getByText("Qabul yopilgan: manzil o'zgarmaydi, summa farqi to'lanmagan summaga qo'shiladi.")).toBeInTheDocument()

    const plov = screen.getByLabelText(/Plov/)
    await user.clear(plov)
    await user.type(plov, '3')
    expect(screen.getByText("Farq: +30 000 so'm")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Buyurtmani saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ addressId: 3, items: [{ menuItemId: 11, qty: 3 }] })
  })

  it('offers a late order after the close only while the server takes one', async () => {
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
    const show = (canAddOrder: boolean) => {
      const { api } = fakeApi({ 'GET /api/cook/today': today({ menu: closed }), 'GET /api/cook/menus/5': closed, 'GET /api/cook/menus/5/orders': { ...orders, canAddOrder } })
      return renderCook(api, { name: 'orders', menuId: 5 })
    }

    const dayAfter = show(true)
    await screen.findByText('Dilnoza')
    expect(await screen.findByRole('button', { name: "Qo'shimcha buyurtma" })).toBeInTheDocument()
    dayAfter.unmount()

    show(false)
    await screen.findByText('Dilnoza')
    expect(screen.queryByRole('button', { name: "Qo'shimcha buyurtma" })).not.toBeInTheDocument()
    // The lists of the day stay reachable.
    expect(screen.getByRole('button', { name: 'Xulosa' })).toBeInTheDocument()
  })

  it('an order that can no longer be changed has neither save nor cancel, and says so', async () => {
    const user = userEvent.setup()
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': { ...orders, orders: [{ ...order, status: 'preparing', canChange: false }], canAddOrder: false },
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [],
    })

    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })

    const [top, bottom] = await screen.findAllByText("Buyurtmani endi o'zgartirib bo'lmaydi")
    expect(top).toHaveAttribute('role', 'status')
    expect(screen.getByLabelText('Izoh').compareDocumentPosition(bottom!)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
    expect(screen.queryByRole('button', { name: 'Buyurtmani saqlash' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Buyurtmani bekor qilish' })).not.toBeInTheDocument()
    await user.type(screen.getByLabelText(/Plov/), '{Enter}')
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)
  })
})
