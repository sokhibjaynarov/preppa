import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CookReceipt, CookReceipts, MenuOrders, Order } from '../api/types.ts'
import type { Impersonation } from './impersonation.ts'
import { menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const order: Order = {
  id: 31, menuId: 5, customerId: 21, customerName: 'Aziz', customerPhone: null, addressId: 3, addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
  status: 'preparing', items: [{ menuItemId: 11, name: 'Palov', qty: 2, unitPrice: 32000, lineTotal: 64000 }], subtotal: 64000, deliveryFee: 8000,
  discount: 0, total: 72000, paymentMethod: 'card', paidStatus: 'unpaid', comment: null, createdAt: '2026-12-08T05:12:00Z', paid: 0, receipt: 'pending', fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null,
}

const pending: CookReceipt = {
  id: 9, status: 'pending', amountAtUpload: 72000, confirmedAmount: null, cardLast4: '0007', cardHolder: 'Malika Karimova',
  cardChanged: false, amountChanged: false, rejectReason: null, createdAt: '2026-12-08T06:26:00Z', decidedAt: null,
}

const view = (receipts: CookReceipt[], changes: Partial<Order> = {}): CookReceipts => ({
  order: { ...order, ...changes }, receipts, attemptsLeft: 5 - receipts.length, card: { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' },
})

const image = '/api/cook/orders/31/receipts/9/image'
const route = { name: 'order-receipt', menuId: 5, orderId: 31 } as const
const readOnly: Impersonation = { cookName: 'Malika opa', canWrite: false, expiresAt: '2099-01-01T00:00:00Z', end: () => Promise.resolve() }

describe('Card receipts (cook)', () => {
  beforeEach(() => {
    URL.createObjectURL = vi.fn(() => 'blob:receipt')
    URL.revokeObjectURL = vi.fn()
  })
  afterEach(() => vi.restoreAllMocks())

  it('marks orders with a receipt in the list and opens the receipt', async () => {
    const user = userEvent.setup()
    const orders: MenuOrders = {
      orders: [order, { ...order, id: 32, customerName: 'Dilnoza', receipt: 'confirmed' }, { ...order, id: 33, customerName: 'Bobur', receipt: 'rejected' }, { ...order, id: 34, customerName: 'Nodira', paymentMethod: 'cash', receipt: null }],
      dishes: [], addresses: [],
    }
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }) }),
      'GET /api/cook/menus/5/orders': orders,
      'GET /api/cook/menus/5': menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }),
      'GET /api/cook/orders/31/receipts': view([pending]),
      [`BLOB ${image}`]: new Blob(['x'], { type: 'image/webp' }),
    })

    renderCook(api, { name: 'orders' })

    const row = async (name: string) => (await screen.findByText(name)).closest('li') as HTMLElement
    expect(within(await row('Aziz')).getByText('Chek yuborildi')).toBeInTheDocument()
    expect(within(await row('Dilnoza')).getByText("To'langan")).toBeInTheDocument()
    expect(within(await row('Bobur')).getByText('Chek rad etildi')).toBeInTheDocument()
    expect(within(await row('Nodira')).queryByRole('button', { name: "Chekni ko'rish" })).not.toBeInTheDocument()

    await user.click(within(await row('Aziz')).getByRole('button', { name: "Chekni ko'rish" }))
    expect(await screen.findByRole('heading', { name: 'Buyurtma #31' })).toBeInTheDocument()
    expect(await screen.findByRole('img', { name: 'Chek rasmi' })).toHaveAttribute('src', 'blob:receipt')
    expect(screen.getByText('Yuborilgan: 08.12.2026 11:26')).toBeInTheDocument()
    expect(screen.getByText("Jami: 72 000 so'm")).toBeInTheDocument()
  })

  it('accepts a receipt in two steps and refreshes the order', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/orders/31/receipts': view([pending]),
      [`BLOB ${image}`]: new Blob(['x']),
      'POST /api/cook/orders/31/receipts/9/confirm': view([{ ...pending, status: 'confirmed', confirmedAmount: 72000 }], { paidStatus: 'paid', receipt: 'confirmed' }),
    })

    renderCook(api, route)
    await user.click(await screen.findByRole('button', { name: "To'lov qabul qilindi" }))
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
    expect(screen.getByText(/bank ilovasida tekshirdingizmi/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Ha, pul tushdi' }))

    expect(calls.filter((call) => call.method === 'POST')).toEqual([{ method: 'POST', path: '/api/cook/orders/31/receipts/9/confirm', body: { amount: 72000 } }])
    expect(await screen.findByText("To'langan")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Rad etish' })).not.toBeInTheDocument()
  })

  it('an order paid in part: shows what is left and confirms that amount', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/orders/31/receipts': view([pending], { paid: 20000 }),
      [`BLOB ${image}`]: new Blob(['x']),
      'POST /api/cook/orders/31/receipts/9/confirm': view([{ ...pending, status: 'confirmed', confirmedAmount: 72000 }], { paid: 72000, paidStatus: 'paid', receipt: 'confirmed' }),
    })

    renderCook(api, route)
    expect(await screen.findByText("Shundan to'lanmagan: 52 000 so'm")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "To'lov qabul qilindi" }))
    await user.click(screen.getByRole('button', { name: 'Ha, pul tushdi' }))

    await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ amount: 52000 }))
    expect(await screen.findByText("To'langan")).toBeInTheDocument()
    expect(screen.queryByText(/Shundan to'lanmagan/)).not.toBeInTheDocument()
  })

  it('the amount changed while the cook looked at the receipt: says so, shows the new one and asks from the start', async () => {
    const user = userEvent.setup()
    let total = 72000
    const { api, calls } = fakeApi({
      'GET /api/cook/orders/31/receipts': () => view([{ ...pending, amountChanged: total !== 72000 }], { total }),
      [`BLOB ${image}`]: new Blob(['x']),
      'POST /api/cook/orders/31/receipts/9/confirm': (body: unknown) => {
        if ((body as { amount: number }).amount !== 95000) {
          total = 95000
          throw new ApiError(409, { code: 'amount_changed', amount: 95000 })
        }
        return view([{ ...pending, status: 'confirmed', confirmedAmount: 95000 }], { total, paidStatus: 'paid', receipt: 'confirmed' })
      },
    })

    renderCook(api, route)
    await user.click(await screen.findByRole('button', { name: "To'lov qabul qilindi" }))
    await user.click(screen.getByRole('button', { name: 'Ha, pul tushdi' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Summa o'zgardi: 72 000 → 95 000 so'm")
    expect(screen.getByText("Jami: 95 000 so'm")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Ha, pul tushdi' })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: "To'lov qabul qilindi" }))
    await user.click(screen.getByRole('button', { name: 'Ha, pul tushdi' }))
    expect(await screen.findByText("To'langan")).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'POST').map((call) => call.body)).toEqual([{ amount: 72000 }, { amount: 95000 }])
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('turns a receipt down with the reason, at most 200 characters', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/orders/31/receipts': view([pending]),
      [`BLOB ${image}`]: new Blob(['x']),
      'POST /api/cook/orders/31/receipts/9/reject': view([{ ...pending, status: 'rejected', rejectReason: 'Summa mos emas' }], { receipt: 'rejected' }),
    })

    renderCook(api, route)
    const reason = await screen.findByLabelText('Rad sababi (ixtiyoriy)')
    expect(reason).toHaveAttribute('maxlength', '200')
    expect(reason).toHaveAttribute('placeholder', 'Masalan, summa mos emas')
    await user.type(reason, '  Summa mos emas ')
    await user.click(screen.getByRole('button', { name: 'Rad etish' }))

    expect(calls.find((call) => call.method === 'POST')).toEqual({ method: 'POST', path: '/api/cook/orders/31/receipts/9/reject', body: { reason: 'Summa mos emas' } })
    expect(await screen.findByText('Chek rad etildi: Summa mos emas')).toBeInTheDocument()
  })

  it('warns when the total or the card changed since the receipt, and lists earlier receipts', async () => {
    const changed = { ...pending, id: 10, amountAtUpload: 64000, amountChanged: true, cardChanged: true, cardLast4: '1234' }
    const earlier = { ...pending, status: 'rejected' as const, rejectReason: 'Xira rasm', createdAt: '2026-12-08T05:30:00Z' }
    const { api } = fakeApi({
      'GET /api/cook/orders/31/receipts': view([changed, earlier]),
      'BLOB /api/cook/orders/31/receipts/10/image': new Blob(['x']),
    })

    renderCook(api, route)
    expect(await screen.findByText("Summa o'zgargan: 64 000 → 72 000 so'm. Tasdiq joriy summaga bo'ladi.")).toBeInTheDocument()
    expect(screen.getByText('Chek oldingi kartaga yuborilgan: •••• 1234')).toBeInTheDocument()
    const history = screen.getByRole('region', { name: 'Oldingi cheklar' })
    expect(within(history).getByText('Chek rad etildi: Xira rasm')).toBeInTheDocument()
  })

  it('a receipt the system turned down (the customer cancelled) says it was not the cook', async () => {
    const dropped = { ...pending, status: 'rejected' as const, rejectedBySystem: true, decidedAt: '2026-12-08T06:40:00Z' }
    const { api } = fakeApi({
      'GET /api/cook/orders/31/receipts': view([dropped], { status: 'cancelled', receipt: 'rejected' }),
      [`BLOB ${image}`]: new Blob(['x']),
    })

    renderCook(api, route)
    expect(await screen.findByText("Buyurtma bekor qilingani yoki to'lov usuli o'zgargani uchun chek ko'rib chiqilmadi.")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Rad etish' })).not.toBeInTheDocument()
  })

  it('shows a refusal of the decision (the order was cancelled meanwhile)', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/orders/31/receipts': view([pending]),
      [`BLOB ${image}`]: new Blob(['x']),
      'POST /api/cook/orders/31/receipts/9/reject': () => {
        throw new ApiError(409, { code: 'order_cancelled' })
      },
    })

    renderCook(api, route)
    await user.click(await screen.findByRole('button', { name: 'Rad etish' }))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
  })

  it.each([
    ['accepted, and the answer was lost', 'confirm', () => { throw new NetworkError() }],
    ['turned down here, accepted on another phone before', 'reject', () => { throw new ApiError(409, { code: 'receipt_confirmed' }) }],
  ])('a receipt %s: the screen shows that it is accepted', async (_, decision, fail) => {
    const user = userEvent.setup()
    let shown = view([pending])
    const { api } = fakeApi({
      'GET /api/cook/orders/31/receipts': () => shown,
      [`BLOB ${image}`]: new Blob(['x']),
      [`POST /api/cook/orders/31/receipts/9/${decision}`]: () => {
        shown = view([{ ...pending, status: 'confirmed', confirmedAmount: 72000 }], { paidStatus: 'paid', receipt: 'confirmed' })
        fail()
      },
    })

    renderCook(api, route)
    if (decision === 'confirm') {
      await user.click(await screen.findByRole('button', { name: "To'lov qabul qilindi" }))
      await user.click(screen.getByRole('button', { name: 'Ha, pul tushdi' }))
    } else await user.click(await screen.findByRole('button', { name: 'Rad etish' }))

    expect(await screen.findByText("To'langan")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Rad etish' })).not.toBeInTheDocument()
  })

  it('an admin acting as the cook never loads the image, and a read-only one cannot decide', async () => {
    const { api } = fakeApi({ 'GET /api/cook/orders/31/receipts': view([pending]) })

    renderCook(api, route, { impersonation: readOnly })
    expect(await screen.findByText("Chek rasmini faqat oshpazning o'zi ko'radi")).toBeInTheDocument()
    expect(api.blob).not.toHaveBeenCalled()
    expect(screen.queryByRole('button', { name: "To'lov qabul qilindi" })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Rad etish' })).not.toBeInTheDocument()
  })

  it('says when the customer has not sent a receipt yet', async () => {
    const { api } = fakeApi({ 'GET /api/cook/orders/31/receipts': view([], { receipt: null }) })
    renderCook(api, route)
    expect(await screen.findByText('Mijoz hali chek yubormagan')).toBeInTheDocument()
  })
})
