import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CookReceipts, Order } from '../api/types.ts'
import { dishRow, menu, plov, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import type { CookCourierLinks } from './courierTypes.ts'
import type { CookRoute } from './routes.ts'

/*
 * Two buttons with one place for what went wrong. The first one is refused, then the second one gets no answer: what is
 * said must be about the second one, or it looks as if nothing had been pressed.
 */

const order: Order = {
  id: 31, menuId: 5, customerId: 22, customerName: 'Malika', customerPhone: null, addressId: null, addressName: 'Olib ketish',
  address: { kind: 'shared', name: 'Olib ketish', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
  status: 'preparing', items: [{ menuItemId: 11, name: 'Plov', qty: 1, unitPrice: 30000, lineTotal: 30000 }], subtotal: 30000, deliveryFee: 0, discount: 0, total: 30000,
  paymentMethod: 'card', paidStatus: 'unpaid', comment: null, createdAt: '2026-12-05T04:00:00Z', paid: 0, fulfillment: 'pickup', deliveryKm: null, customerPaysDriver: false, readyAt: null,
}
const receipts: CookReceipts = {
  order, attemptsLeft: 4, card: null,
  receipts: [{
    id: 9, status: 'pending', amountAtUpload: 30000, confirmedAmount: null, cardLast4: '0007', cardHolder: null, cardChanged: false, amountChanged: false, rejectReason: null,
    createdAt: '2026-12-05T06:26:00Z', decidedAt: null,
  }],
}
const links: CookCourierLinks = {
  addresses: [{ id: 3, kind: 'shared', title: 'IT Park', orders: 1, cash: 30000, linkId: 7, hidden: false }],
  links: [{
    id: 7, courierName: 'Jasur', state: 'active', url: null, addressIds: [3], createdAt: '2026-12-05T07:00:00Z', expiresAt: '2026-12-06T07:00:00Z', startedAt: null,
    expected: 30000, marked: 30000, pending: 30000, confirmed: 0, difference: 0, cookMarked: 0,
    payments: [{ id: 51, orderId: 31, addressId: 3, customerName: 'Malika', amount: 30000, status: 'pending', createdAt: '2026-12-05T08:00:00Z' }],
  }],
}
const open = menu({ status: 'open', sellMode: 'mixed', deadlineAt: '2099-01-01T06:00:00Z', items: [dishRow({ id: 12, dishId: 1, name: 'Plov', listed: false, soldCount: 5 })] })
const closed = menu({ status: 'closed' })

type Case = { where: string; route: CookRoute; reads: Record<string, unknown>; first: [post: string, buttons: string[], code: string, words: string]; second: [post: string, buttons: string[]] }
const cases: Case[] = [
  {
    where: "a customer's receipt", route: { name: 'order-receipt', menuId: 5, orderId: 31 },
    reads: { 'GET /api/cook/orders/31/receipts': receipts, 'BLOB /api/cook/orders/31/receipts/9/image': new Blob(['x']) },
    first: ['POST /api/cook/orders/31/receipts/9/confirm', ["To'lov qabul qilindi", 'Ha, pul tushdi'], 'pending_courier_payments', 'Avval kuryer kiritgan naqdni tasdiqlang yoki rad eting'],
    second: ['POST /api/cook/orders/31/receipts/9/reject', ['Rad etish']],
  },
  {
    where: "a courier's cash", route: { name: 'courier', menuId: 5 },
    reads: { 'GET /api/cook/menus/5/courier-links': links, 'GET /api/cook/settings': { displayName: 'Malika opa' } },
    first: ['POST /api/cook/courier-payments/51/confirm', ['Tasdiqlash: Malika'], 'courier_payment_exceeds_debt', "Buyurtmaning qoldig'i kuryer kiritganidan kam"],
    second: ['POST /api/cook/courier-payments/51/reject', ['Rad etish: Malika', 'Ha, rad etish']],
  },
  {
    where: 'a pickup order', route: { name: 'orders', menuId: 5 },
    reads: { 'GET /api/cook/today': today({ menu: closed }), 'GET /api/cook/menus/5': closed, 'GET /api/cook/menus/5/orders': { orders: [order], dishes: [], addresses: [] } },
    first: ['POST /api/cook/orders/31/ready', ['Tayyor'], 'order_cancelled', 'Buyurtma bekor qilingan'],
    second: ['POST /api/cook/orders/31/complete', ['Berildi']],
  },
  {
    where: "a menu's row", route: { name: 'menu', id: 5 },
    reads: { 'GET /api/cook/menus/5': open, 'GET /api/cook/groups': [], 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [] },
    first: ['PATCH /api/cook/menus/5/items/12', ['Saqlash'], 'menu_busy', 'Menyu hozir band'],
    second: ['POST /api/cook/menus/5/items', ["Alohida sotishga qo'yish"]],
  },
  {
    where: "a menu's deadline", route: { name: 'menu', id: 5 },
    reads: { 'GET /api/cook/menus/5': open, 'GET /api/cook/groups': [], 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [] },
    first: ['POST /api/cook/menus/5/extend-deadline', ["Deadline'ni uzaytirish (+15 daqiqa)"], 'menu_busy', 'Menyu hozir band'],
    second: ['POST /api/cook/menus/5/close-now', ['Qabulni hozir yopish', 'Ha, hozir yopish']],
  },
]

describe('two actions with one place for the error', () => {
  it.each(cases)('$where: what is said is about the one pressed last', async ({ route, reads, first, second }) => {
    URL.createObjectURL = () => 'blob:receipt'
    URL.revokeObjectURL = () => {}
    const user = userEvent.setup()
    const [refused, refusedButtons, code, words] = first
    const [lost, lostButtons] = second
    const { api } = fakeApi({ ...reads, [refused]: () => { throw new ApiError(409, { code }) }, [lost]: () => { throw new NetworkError() } })
    renderCook(api, route)
    const press = async (names: string[]) => {
      for (const name of names) await user.click(await screen.findByRole('button', { name }))
    }

    await press(refusedButtons)
    expect(await screen.findByRole('alert')).toHaveTextContent(words)
    await press(lostButtons)
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent("Xatolik yuz berdi. Qaytadan urinib ko'ring."))
    expect(within(screen.getByRole('main')).queryByText(new RegExp(words))).not.toBeInTheDocument()
  })
})
