import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { customerMenu, customerOrder, groupRef, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

async function toCart(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

describe('cart address (SPEC "Manzillar va xarita")', () => {
  it('pre-selects the default address; another one can be chosen for this order and is sent with it', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, home],
      'POST /api/customer/menus/5/orders': { order: customerOrder({ addressId: 30, addressName: 'Uy' }), creditLimitExceeded: false },
      'GET /api/customer/orders/40': customerOrder({ addressId: 30, addressName: 'Uy' }),
    })
    renderCustomer(api, { groupRef })

    await toCart(user)
    expect(screen.getByText('IT Park, 3-qavat')).toBeInTheDocument()
    expect(screen.getByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^Uy, 4/ }))

    expect(screen.getByText('Uy, 4-qavat')).toBeInTheDocument()
    expect(screen.getByText("Yetkazish: 8 000 so'm")).toBeInTheDocument()
    // A personal address has no bonuses: the group's progress is not shown for it.
    expect(screen.queryByRole('progressbar')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 38 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ addressId: 30, group: groupRef })
    expect(calls.some((call) => call.method === 'PATCH')).toBe(false) // the default stays
  })

  it('offers a new address from the cart', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: "Yangi manzil qo'shish" }))

    expect(await screen.findByRole('heading', { name: 'Yangi manzil' })).toBeInTheDocument()
    expect(screen.getByLabelText('Nomi (masalan, Uy yoki Ish)')).toBeInTheDocument()
  })
})
