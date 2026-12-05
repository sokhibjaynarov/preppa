import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CustomerAddress } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, groupRef, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

async function toCart(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

const bank: CustomerAddress = { ...itPark, id: 4, name: 'Bank', addressText: 'Amir Temur 64', floor: null, deliveryFee: 7000, isDefault: false, hasBonuses: false }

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

  it('shows the bonus note only for a shared address that has bonus rules', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, bank, home],
    })
    renderCustomer(api, { groupRef })

    await toCart(user)
    const note = 'Manzil bonusi qabul yopilganda hisoblanadi.'
    expect(screen.getByText(note)).toBeInTheDocument() // IT Park: shared, has a rule

    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^Bank/ }))
    expect(screen.getByText('Bank')).toBeInTheDocument()
    expect(screen.queryByText(note)).not.toBeInTheDocument() // shared, no rule

    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^Uy, 4-qavat/ }))
    expect(screen.queryByText(note)).not.toBeInTheDocument() // personal
  })

  it('lists the addresses as rows: name in bold, the address text below, the fee at the right', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, home],
    })
    renderCustomer(api, { groupRef })

    await toCart(user)
    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    const row = await screen.findByRole('button', { name: /^Uy, 4-qavat/ })

    const title = within(row).getByText('Uy, 4-qavat')
    expect(title.tagName).toBe('B')
    const text = within(row).getByText("Navoiy ko'chasi 12")
    expect(text.tagName).not.toBe('B')
    expect(title.contains(text)).toBe(false) // the text is its own line, not run into the title
    const fee = within(row).getByText("Yetkazish: 8 000 so'm")
    expect(fee.className).toMatch(/\btext-right\b/)
    expect(row).toHaveAttribute('aria-pressed', 'false')
  })
})
