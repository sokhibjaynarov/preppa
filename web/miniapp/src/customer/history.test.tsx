import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerBalance, CustomerMenuDays, CustomerOrder } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, deliveryTerms, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const balance: CustomerBalance = {
  debt: 30_000,
  card: { number: '8600123456789012', holder: 'Malika' },
}

const yesterday = customerOrder({
  id: 30,
  menuId: 4,
  menuDate: '2026-12-04',
  status: 'delivered',
  editable: false,
  items: [
    { menuItemId: 91, dishId: 1, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 },
    { menuItemId: 92, dishId: 8, name: 'Manti', qty: 1, unitPrice: 25000, lineTotal: 25000 },
  ],
})

describe('customer history and balance', () => {
  it('shows past orders and what is still unpaid', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [yesterday], nextBefore: null },
      'GET /api/customer/balance': balance,
    })
    renderCustomer(api, { page: 'orders' })

    const card = await screen.findByRole('region', { name: "To'lanmagan" })
    expect(within(card).getByText("30 000 so'm")).toBeInTheDocument()
    expect(within(card).getAllByText(/To'lanmagan/)).toHaveLength(1)
    expect(within(card).getByRole('button', { name: "To'lash: karta raqamini nusxalash" })).toBeInTheDocument()
    expect(within(card).getByText(/Karta: 8600 1234 5678 9012/)).toBeInTheDocument()
    expect(await screen.findByText(/Plov × 2, Manti × 1/)).toBeInTheDocument()
  })

  it('copies the card number as digits, and shows it in fours when it cannot copy', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [yesterday], nextBefore: null },
      'GET /api/customer/balance': balance,
    })
    renderCustomer(api, { page: 'orders' })
    const pay = await screen.findByRole('button', { name: "To'lash: karta raqamini nusxalash" })

    await user.click(pay)
    expect(await screen.findByText('Karta raqami nusxalandi')).toBeInTheDocument()
    expect(await navigator.clipboard.readText()).toBe('8600123456789012')

    vi.spyOn(navigator.clipboard, 'writeText').mockRejectedValue(new Error('denied'))
    document.execCommand = () => false
    await user.click(pay)
    expect(await screen.findByText("Nusxalab bo'lmadi. Karta raqami: 8600 1234 5678 9012")).toBeInTheDocument()
  })

  it.each<[string, CustomerOrder[], boolean]>([
    ['every order is paid', [customerOrder({ ...yesterday, paidStatus: 'paid' })], true],
    ['one was cancelled, the rest are paid', [customerOrder({ ...yesterday, paidStatus: 'paid' }), customerOrder({ id: 29, status: 'cancelled' })], true],
    ['there are no orders', [], false],
    ['the only order was cancelled', [customerOrder({ status: 'cancelled' })], false],
    ['a new order waits for its menu to close', [customerOrder(), customerOrder({ ...yesterday, paidStatus: 'paid' })], false],
  ])('nothing is unpaid, %s', async (_, orders, paid) => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders, nextBefore: null },
      'GET /api/customer/balance': { ...balance, debt: 0 },
    })
    const { client } = renderCustomer(api, { page: 'orders' })
    await screen.findByRole('heading', { name: 'Buyurtmalarim' })
    await waitFor(() => expect(client.isFetching()).toBe(0))

    if (paid) expect(await screen.findByRole('region', { name: "Hammasi to'langan" })).toBeInTheDocument()
    else expect(screen.queryByText(/to'langan/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/To'lanmagan/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /To'lash/ })).not.toBeInTheDocument()
  })

  it('"Takrorlash" fills the cart of the day taking orders with the same dishes still on the menu', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [yesterday], nextBefore: null },
      'GET /api/customer/balance': { ...balance, debt: 0 },
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/5': customerMenu(),
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await user.click(await screen.findByRole('button', { name: 'Takrorlash' }))

    // Plov (dish 1) is item 11 today; Manti is not on today's menu.
    expect(await screen.findByRole('button', { name: "Buyurtma berish — 60 000 so'm" })).toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Plov soni' })).toHaveTextContent('2')
  })

  it('"Takrorlash" of a picked-up order comes back as pickup (step 19)', async () => {
    const user = userEvent.setup()
    const pickup = { text: 'Chilonzor 9, 12-uy', landmark: null, note: null, point: null }
    const { api } = fakeApi({
      'GET /api/customer/me': me({ cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', delivery: deliveryTerms({ pickup }) } }),
      'GET /api/customer/orders?limit=20': { orders: [{ ...yesterday, fulfillment: 'pickup', addressId: null, deliveryFee: 0 }], nextBefore: null },
      'GET /api/customer/balance': { ...balance, debt: 0 },
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/5': customerMenu(),
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await user.click(await screen.findByRole('button', { name: 'Takrorlash' }))
    await user.click(await screen.findByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('heading', { name: 'Savat' })
    expect(screen.getByText('Olib ketish: bepul')).toBeInTheDocument()
  })
})

describe('"Takrorlash" says what happened', () => {
  const older = customerOrder({ ...yesterday, id: 29, menuDate: '2026-12-03' })
  function history(overrides: Record<string, unknown> = {}) {
    return fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [yesterday, older], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/5': customerMenu(),
      ...overrides,
    })
  }
  const repeat = async (user: ReturnType<typeof userEvent.setup>, row = 0) => {
    await user.click((await screen.findAllByRole('button', { name: 'Takrorlash' }))[row]!)
  }
  const row = (date: string) => screen.getByRole('button', { name: new RegExp(`^${date}`) }).closest('li')!

  it('names the dishes and portions that did not fit, on the menu screen it opens', async () => {
    const user = userEvent.setup()
    const { api } = history({
      'GET /api/customer/orders?limit=20': {
        orders: [{ ...yesterday, items: [{ ...yesterday.items[0]!, qty: 5 }, yesterday.items[1]!] }],
        nextBefore: null,
      },
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await repeat(user)

    // Three portions of Plov are left, Manti is not on the menu.
    expect(await screen.findByRole('button', { name: "Buyurtma berish — 90 000 so'm" })).toBeInTheDocument()
    expect(screen.getByText("Savatga qo'shilmadi: Plov × 2, Manti × 1. Menyuda yo'q yoki porsiyasi yetmadi.")).toBeInTheDocument()

    // It belongs to this visit: the tab opens a clean menu.
    await user.click(screen.getByRole('button', { name: 'Menyu' }))
    expect(screen.queryByText(/Savatga qo'shilmadi/)).not.toBeInTheDocument()
  })

  it('says nothing when everything fits', async () => {
    const user = userEvent.setup()
    const { api } = history({ 'GET /api/customer/orders?limit=20': { orders: [{ ...yesterday, items: [yesterday.items[0]!] }], nextBefore: null } })
    renderCustomer(api, { page: 'orders', menuId: null })

    await repeat(user)

    expect(await screen.findByRole('button', { name: "Buyurtma berish — 60 000 so'm" })).toBeInTheDocument()
    expect(screen.queryByText(/Savatga qo'shilmadi/)).not.toBeInTheDocument()
  })

  it('a lost connection is said as such, under that order, with a retry', async () => {
    const user = userEvent.setup()
    let online = false
    const { api } = history({
      'GET /api/customer/menus/available': (): CustomerMenuDays => {
        if (!online) throw new NetworkError()
        return menuDays([menuDay({ id: 5, date: '2026-12-05' })])
      },
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await repeat(user, 1)

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Server bilan aloqa yo'q")
    expect(row('03.12.2026')).toContainElement(alert)
    expect(screen.queryByText("Bugungi menyu yo'q")).not.toBeInTheDocument()

    online = true
    await user.click(within(alert).getByRole('button', { name: 'Qaytadan urinish' }))
    expect(await screen.findByRole('button', { name: "Buyurtma berish — 60 000 so'm" })).toBeInTheDocument()
  })

  it.each([
    ['no day has a menu', { 'GET /api/customer/menus/available': menuDays([]) }],
    [
      'the menu is gone by then',
      {
        'GET /api/customer/menus/5': () => {
          throw new ApiError(404, {})
        },
      },
    ],
  ])('"Bugungi menyu yo\'q" only when the server says so: %s', async (_, overrides) => {
    const user = userEvent.setup()
    const { api } = history(overrides)
    renderCustomer(api, { page: 'orders', menuId: null })

    await repeat(user)

    const note = await screen.findByText("Bugungi menyu yo'q")
    expect(row('04.12.2026')).toContainElement(note)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})
