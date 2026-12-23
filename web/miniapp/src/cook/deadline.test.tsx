import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { Menu, MenuOrders, MenuSummary, Order } from '../api/types.ts'
import { doneChecklist, menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const summary: MenuSummary = {
  menuId: 5,
  date: '2026-12-05',
  status: 'closed',
  final: true,
  orders: 2,
  total: 82000,
  kitchen: [
    { dishId: 1, name: 'Plov', qty: 2, sources: [] },
    { dishId: 2, name: 'Salat', qty: 1, sources: [] },
  ],
  sets: [],
  addresses: [
    {
      addressId: 3,
      name: 'IT Park',
      kind: 'shared',
      lat: 41.3385,
      lng: 69.3342,
      addressText: "Mirzo Ulug'bek 1",
      entrance: null,
      floor: '3',
      apartment: null,
      landmark: null,
      note: null,
      contactName: 'Kotiba Zuhra',
      contactPhone: '+998909998877',
      orders: 2,
      total: 82000,
      cash: 35000,
      packing: [
        {
          orderId: 31, customerName: 'Aziz', items: [{ menuItemId: 11, name: 'Plov', qty: 1 }, { menuItemId: 12, name: 'Salat', qty: 1 }],
          comment: null, total: 47000, paymentMethod: 'card', paidStatus: 'unpaid', late: false,
        },
        {
          orderId: 32, customerName: 'Dilnoza', items: [{ menuItemId: 11, name: 'Plov', qty: 1 }],
          comment: 'Piyozsiz', total: 35000, paymentMethod: 'cash', paidStatus: 'unpaid', late: true,
        },
      ],
    },
  ],
}

const order: Order = {
  id: 32,
  menuId: 5,
  customerId: 21,
  customerName: 'Dilnoza',
  customerPhone: null,
  addressId: 3,
  addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
  status: 'preparing',
  items: [{ menuItemId: 11, name: 'Plov', qty: 1, unitPrice: 30000, lineTotal: 30000 }],
  subtotal: 30000,
  deliveryFee: 5000,
  discount: 0,
  total: 35000,
  paymentMethod: 'cash',
  paidStatus: 'unpaid',
  comment: null,
  createdAt: '2026-12-05T04:00:00Z',
  paid: 0,
  fulfillment: 'delivery',
  deliveryKm: null,
  customerPaysDriver: false,
  readyAt: null,
}

const orders = (paid: Order['paidStatus'] = 'unpaid'): MenuOrders => ({
  orders: [{ ...order, paidStatus: paid }],
  dishes: [{ menuItemId: 11, name: 'Plov', qty: 1 }],
  addresses: [{ addressId: 3, name: 'IT Park', orders: 1, total: 35000 }],
})

const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })

describe('Deadline summary and after the close (step 7)', () => {
  it('shows the kitchen, packing and delivery lists', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus/5/summary': summary })

    renderCook(api, { name: 'summary', menuId: 5 })

    const kitchen = await screen.findByRole('region', { name: "Oshxona ro'yxati" })
    expect(within(kitchen).getByText('Plov × 2')).toBeInTheDocument()
    expect(within(kitchen).getByText('Salat × 1')).toBeInTheDocument()

    const packing = screen.getByRole('region', { name: "Qadoqlash ro'yxati" })
    expect(within(packing).getByText('Plov × 1, Salat × 1')).toBeInTheDocument()
    expect(within(packing).getByText('Izoh: Piyozsiz')).toBeInTheDocument()
    expect(within(packing).getByText("· qo'shimcha")).toBeInTheDocument()

    const delivery = screen.getByRole('region', { name: "Yetkazish ro'yxati" })
    expect(within(delivery).getByText("Mirzo Ulug'bek 1, 3-qavat")).toBeInTheDocument()
    expect(within(delivery).getByRole('link', { name: '+998909998877' })).toHaveAttribute('href', 'tel:+998909998877')
    expect(within(delivery).getByText("Naqd yig'iladi: 35 000 so'm")).toBeInTheDocument()
    expect(screen.getByText(/yakuniy/)).toBeInTheDocument()
  })

  it("marks an address's cash orders paid in one tap", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5/summary': summary,
      'POST /api/cook/menus/5/addresses/3/cash-paid': { paidOrderIds: [32] },
    })

    renderCook(api, { name: 'summary', menuId: 5 })
    await user.click(await screen.findByRole('button', { name: "IT Park: naqd hammasi to'landi" }))

    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/menus/5/addresses/3/cash-paid')).toBe(true)
  })

  it('before the close: the current state, no cash button', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus/5/summary': { ...summary, status: 'open', final: false } })

    renderCook(api, { name: 'summary', menuId: 5 })

    expect(await screen.findByText(/joriy holat/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /naqd hammasi/ })).not.toBeInTheDocument()
  })

  it('marks one order paid in cash after the close; a paid order shows it', async () => {
    const user = userEvent.setup()
    let paid = false
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({ menu: closed }),
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': () => orders(paid ? 'paid' : 'unpaid'),
      'POST /api/cook/orders/32/payment': () => {
        paid = true
        return { ...order, paidStatus: 'paid' }
      },
    })

    renderCook(api, { name: 'orders' })
    await user.click(await screen.findByRole('button', { name: "To'landi: naqd" }))

    expect(calls.find((call) => call.path === '/api/cook/orders/32/payment')?.body).toEqual({ method: 'cash' })
    expect(await screen.findByText("To'langan ✓")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "To'landi: naqd" })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Qo'shimcha buyurtma" })).toBeInTheDocument()
  })

  it('no pay buttons while the menu is open', async () => {
    const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/menus/5': open,
      'GET /api/cook/menus/5/orders': orders(),
    })

    renderCook(api, { name: 'orders' })

    expect(await screen.findByText('Dilnoza')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "To'landi: naqd" })).not.toBeInTheDocument()
  })

  it('moves the deadline 15 minutes later and opens the summary', async () => {
    const user = userEvent.setup()
    const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/start': doneChecklist,
      'POST /api/cook/menus/5/extend-deadline': { ...open, deadlineAt: '2099-01-01T06:15:00Z' },
      'GET /api/cook/menus/5/summary': { ...summary, status: 'open', final: false },
    })

    renderCook(api)
    await user.click(await screen.findByRole('button', { name: '+15 daqiqa' }))
    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/menus/5/extend-deadline')).toBe(true)

    await user.click(screen.getByRole('button', { name: 'Xulosa' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Xulosa' })).toBeInTheDocument()
  })

  it('no "+15 daqiqa" once the menu is closed', async () => {
    const { api } = fakeApi({ 'GET /api/cook/today': today({ menu: closed }), 'GET /api/cook/start': doneChecklist })

    renderCook(api)

    expect(await screen.findByText('Yopilgan')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: '+15 daqiqa' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Xulosa' })).toBeInTheDocument()
  })
})

describe('a screen left open while the menu closes', () => {
  beforeEach(() => vi.useFakeTimers({ shouldAdvanceTime: true }))
  afterEach(() => vi.useRealTimers())

  const open = menu({ status: 'open', deadlineAt: '2026-12-05T06:00:00Z' })
  const pass = (seconds: number) => act(() => vi.advanceTimersByTimeAsync(seconds * 1000))
  /** The server; its menu closes when the test says so. */
  const server = () => {
    const state: { menu: Menu } = { menu: open }
    const isOpen = () => state.menu.status === 'open'
    const fake = fakeApi({
      'GET /api/cook/today': () => today({ menu: state.menu }),
      'GET /api/cook/menus/5': () => state.menu,
      'GET /api/cook/menus/5/orders': () => ({ ...orders(), orders: [{ ...order, status: isOpen() ? 'accepted' : 'preparing' }] }),
      'GET /api/cook/menus/5/summary': () =>
        isOpen() ? { ...summary, status: 'open', final: false, kitchen: [{ dishId: 1, name: 'Plov', qty: 2, sources: [] }] } : { ...summary, kitchen: [{ dishId: 1, name: 'Plov', qty: 9, sources: [] }] },
    })
    const reads = (path: string) => fake.calls.filter((call) => call.path === path).length
    return { ...fake, reads, close: () => { state.menu = closed } }
  }

  it('"Buyurtmalar": within 10 seconds the menu is closed there too, with what the cook does after the close', async () => {
    const { api, reads, close } = server()
    renderCook(api, { name: 'orders' })
    expect(await screen.findByText('Qabul ochiq')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Buyurtma qo'shish" })).toBeInTheDocument()

    close()
    await pass(10)

    expect(screen.getByText('Yopilgan')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "To'landi: naqd" })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Qo'shimcha buyurtma" })).toBeInTheDocument()

    const before = reads('/api/cook/menus/5')
    await pass(60)
    expect(reads('/api/cook/menus/5')).toBe(before)
  })

  it('"Xulosa": within 10 seconds the lists are the final ones', async () => {
    const { api, reads, close } = server()
    renderCook(api, { name: 'summary', menuId: 5 })
    expect(await screen.findByText(/joriy holat/)).toBeInTheDocument()
    expect(screen.getByText('Plov × 2')).toBeInTheDocument()

    close()
    await pass(10)

    expect(screen.getByText(/yakuniy/)).toBeInTheDocument()
    expect(screen.getByText('Plov × 9')).toBeInTheDocument()

    const before = reads('/api/cook/menus/5/summary')
    await pass(60)
    expect(reads('/api/cook/menus/5/summary')).toBe(before)
  })
})

describe('"Buyurtmalar" whose menu did not load', () => {
  it('shows the orders and says so, for "To\'landi" cannot be there; the retry brings it', async () => {
    const user = userEvent.setup()
    let up = false
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: closed }),
      'GET /api/cook/menus/5': () => {
        if (!up) throw new ApiError(500, {})
        return closed
      },
      'GET /api/cook/menus/5/orders': orders(),
    })
    renderCook(api, { name: 'orders' })

    expect(await screen.findByText('Dilnoza')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "To'landi: naqd" })).not.toBeInTheDocument()
    up = true
    await user.click(within(await screen.findByRole('alert')).getByRole('button', { name: 'Qaytadan urinish' }))

    expect(await screen.findByRole('button', { name: "To'landi: naqd" })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})
