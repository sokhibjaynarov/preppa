import { screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookReceipts, CookReport, CustomerDebtDetail } from '../api/types.ts'
import { menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

/** Telegram's gray is for labels and hints: a sum, a count or a status is read in the text's own colour. */
const gray = (element: HTMLElement) => element.closest('.text-tg-hint')

const group = { id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'kicked', linked: false, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: '2026-12-02T00:00:00Z', language: 'uz', addressIds: [] }

const card = {
  id: 1, firstName: 'Dilnoza', phone: null, managedByCook: false, canMessage: true, debt: 15_000, ledgerBalance: -15_000,
  addressName: null, orderCount: 2, lastOrderDate: '2026-12-02', addresses: [], payments: [],
  unpaidOrders: [{ orderId: 12, menuId: 4, menuDate: '2026-12-02', total: 30_000, paid: 15_000, remaining: 15_000 }],
} as CustomerDebtDetail

const bucket = { start: '2026-12-14', end: '2026-12-14', orders: 4, sales: 150_000, received: 90_000, refunded: 0, net: 90_000 }
const report: CookReport = {
  granularity: 'day', today: '2026-12-14', buckets: [bucket], selected: bucket, averageCheck: 37_500,
  dishes: [{ dishId: 1, name: 'Plov', qty: 5, total: 150_000 }],
  addresses: [{ addressId: 3, name: 'IT Park', personal: false, orders: 3, total: 110_000 }],
  unpaid: { total: 0, ledgerDebt: 0, customers: 0 },
}

const courierLink = (startedAt: string | null) => ({
  id: startedAt ? 8 : 7, courierName: 'Jasur', state: 'active', url: null, addressIds: [3], createdAt: '2026-12-05T07:00:00Z', expiresAt: '2026-12-06T07:00:00Z',
  startedAt, expected: 35_000, marked: 0, pending: 0, confirmed: 0, difference: 35_000, cookMarked: 0, payments: [],
})

const receipts = {
  order: {
    id: 31, menuId: 5, customerId: 21, customerName: 'Aziz', addressId: 3, addressName: 'IT Park', address: { kind: 'shared', name: 'IT Park' },
    status: 'preparing', items: [], total: 72_000, paid: 0, paymentMethod: 'card',
  },
  receipts: [{
    id: 9, status: 'rejected', amountAtUpload: 72_000, confirmedAmount: null, cardLast4: null, cardHolder: null, cardChanged: false, amountChanged: false,
    rejectReason: null, createdAt: '2026-12-08T06:26:00Z', decidedAt: null,
  }],
  attemptsLeft: 4, card: null,
} as unknown as CookReceipts

describe('no sum, count or status in gray', () => {
  it('today: the orders at an address', async () => {
    const data = today({ date: '2026-12-05', menu: menu({ status: 'closed' }), addresses: [{ addressId: 3, name: 'IT Park', orders: 4 }] })
    renderCook(fakeApi({ 'GET /api/cook/today': data, 'GET /api/cook/dishes': [] }).api, { name: 'today' })

    expect(gray(await screen.findByText('4 ta'))).toBeNull()
  })

  it('a group the bot was removed from', async () => {
    renderCook(fakeApi({ 'GET /api/cook/groups': [group], 'GET /api/cook/group-link': { link: 'https://t.me/x' } }).api, { name: 'groups' })

    expect(gray(await screen.findByText('Bot guruhdan chiqarilgan'))).toBeNull()
  })

  it('what an unpaid order is of', async () => {
    renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': card }).api, { name: 'customer', id: 1 })

    expect(gray(await screen.findByText(/Jami 30 000/))).toBeNull()
  })

  it('a menu row: how many were sold', async () => {
    renderCook(fakeApi({ 'GET /api/cook/menus/5': menu({ status: 'open' }), 'GET /api/cook/dishes': [], 'GET /api/cook/sets': [], 'GET /api/cook/groups': [] }).api, { name: 'menu', id: 5 })

    expect(gray((await screen.findAllByText(/2 \/ 5|2\/5/))[0]!)).toBeNull()
  })

  it("a courier's link: whether they are on the way, and until when it works", async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5/courier-links': {
        addresses: [{ id: 3, kind: 'shared', title: 'IT Park', orders: 1, cash: 35_000, linkId: 7, hidden: false }],
        links: [courierLink(null), courierLink('2026-12-05T07:30:00Z')],
      },
      'GET /api/cook/settings': {},
    })
    renderCook(api, { name: 'courier', menuId: 5 })

    expect(gray(await screen.findByText("Hali yo'lga chiqmagan"))).toBeNull()
    expect(gray(screen.getByText("Yo'lga chiqdi: 12:30"))).toBeNull()
    for (const until of screen.getAllByText(/gacha amal qiladi/)) expect(gray(until)).toBeNull()
  })

  it('a card receipt: whose it is, for what sum and when it came', async () => {
    const { api } = fakeApi({ 'GET /api/cook/orders/31/receipts': receipts, 'BLOB /api/cook/orders/31/receipts/9/image': () => { throw new ApiError(404, {}) } })
    renderCook(api, { name: 'order-receipt', menuId: 5, orderId: 31 })

    expect(gray(await screen.findByText(/Chekdagi buyurtma summasi: 72 000/))).toBeNull()
    expect(gray(screen.getByText('Yuborilgan: 08.12.2026 11:26'))).toBeNull()
    expect(gray(screen.getByText('Aziz · IT Park'))).toBeNull()
  })

  it('the reports', async () => {
    renderCook(fakeApi({ 'GET /api/cook/reports?granularity=day': report }).api, { name: 'reports' })

    expect(gray(await screen.findByText(/5 ta · 150 000/))).toBeNull()
    expect(gray(screen.getByText(/3 ta buyurtma · 110 000/))).toBeNull()
    const period = screen.getByRole('button', { name: /150 000/, pressed: true })
    expect(period.querySelector('.text-tg-hint')).toBeNull()
  })
})
