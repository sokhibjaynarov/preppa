import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CustomerBalance } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, deliveryTerms, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const balance: CustomerBalance = {
  debt: 30_000,
  card: { number: '8600 1234 5678 9012', holder: 'Malika' },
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

    expect(await screen.findByText("To'lanmagan: 30 000 so'm")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "To'lash: karta raqamini nusxalash" })).toBeInTheDocument()
    expect(screen.getByText(/Plov × 2, Manti × 1/)).toBeInTheDocument()
    expect(screen.getByText(/Karta: 8600 1234 5678 9012/)).toBeInTheDocument()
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
