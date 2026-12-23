import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CookCustomerRow } from '../api/types.ts'
import { menu } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const row = (patch: Partial<CookCustomerRow>): CookCustomerRow => ({
  id: 1, userId: 1, firstName: 'Dilnoza', phone: null, addressId: null, managedByCook: false, debt: 0, ledgerBalance: 0,
  canMessage: true, addressName: null, orderCount: 3, lastOrderDate: null, ...patch,
})

describe('a customer who never ordered', () => {
  it('is not called paid, in the row or in the filter', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [row({}), row({ id: 2, firstName: 'Sardor', orderCount: 0 })] })
    renderCook(api, { name: 'customers' })

    const newcomer = await screen.findByRole('button', { name: /Sardor/ })
    expect(newcomer).toHaveTextContent('Hali buyurtma bermagan')
    expect(within(newcomer).queryByText("To'langan")).not.toBeInTheDocument()

    const paid = screen.getByRole('button', { name: /^To'langan/ })
    expect(paid).toHaveTextContent('1')
    await user.click(paid)
    expect(screen.getByRole('button', { name: /Dilnoza/ })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Sardor/ })).not.toBeInTheDocument()
  })
})

describe('a customer whose order is on a menu that is still open', () => {
  const waiting = row({ id: 2, firstName: 'Sardor', orderCount: 1, waitingOrders: 1 })

  it('is not called paid, in the row or in the filter: nothing is charged before the close', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [row({ waitingOrders: 0 }), waiting] })
    renderCook(api, { name: 'customers' })

    const newOrder = await screen.findByRole('button', { name: /Sardor/ })
    expect(newOrder).toHaveTextContent('Menyu hali ochiq')
    expect(newOrder).not.toHaveTextContent("To'langan")

    await user.click(screen.getByRole('button', { name: "To'langan 1" }))
    expect(screen.getByRole('button', { name: /Dilnoza/ })).toHaveTextContent("To'langan")
    expect(screen.queryByRole('button', { name: /Sardor/ })).not.toBeInTheDocument()
  })

  it('and who has not paid for an earlier one: the sum is what the row says', async () => {
    renderCook(fakeApi({ 'GET /api/cook/customers?sort=debt': [{ ...waiting, orderCount: 2, debt: 35_000, ledgerBalance: -35_000 }] }).api, { name: 'customers' })

    const owes = await screen.findByRole('button', { name: /Sardor/ })
    expect(owes).toHaveTextContent("To'lanmagan35 000 so'm")
    expect(owes).not.toHaveTextContent('Menyu hali ochiq')
  })
})

describe('the delivery time of a menu', () => {
  it('is called a range, not its start', async () => {
    renderCook(fakeApi({ 'GET /api/cook/menus/5': menu({ status: 'closed' }) }).api, { name: 'menu', id: 5 })

    expect(await screen.findByText(/Yetkazish: 12:30–13:30/)).toBeInTheDocument()
    expect(screen.queryByText(/Yetkazish boshlanishi/)).not.toBeInTheDocument()
  })
})
