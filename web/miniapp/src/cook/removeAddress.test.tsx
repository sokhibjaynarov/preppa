import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CustomerDebtDetail } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const address = { id: 9, cookCustomerId: 1, active: true, name: 'Uy', addressText: 'Amir Temur 1', lat: 41.3, lng: 69.2, entrance: null, floor: null, apartment: null, landmark: null, note: null, contactName: null, contactPhone: null }
const card = {
  id: 1, firstName: 'Dilnoza', phone: null, managedByCook: true, canMessage: false, debt: 0, ledgerBalance: 0, addressName: null,
  orderCount: 0, lastOrderDate: null, unpaidOrders: [], payments: [], addresses: [address],
} as unknown as CustomerDebtDetail

describe("a phone customer's address", () => {
  it('is removed after a question', async () => {
    const user = userEvent.setup()
    let removed = false
    const { api, calls } = fakeApi({
      'GET /api/cook/customers/1/debt': () => (removed ? { ...card, addresses: [] } : card),
      'POST /api/cook/customers/1/addresses/9/deactivate': () => {
        removed = true
        return undefined
      },
    })
    renderCook(api, { name: 'customer', id: 1 })

    await user.click(await screen.findByRole('button', { name: "Uy manzilini o'chirish" }))
    const question = screen.getByRole('group', { name: "Uy manzilini o'chirish" })
    expect(question).toHaveTextContent("Eski buyurtmalarda u qoladi")
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
    await user.click(within(question).getByRole('button', { name: "Ha, o'chirish" }))

    await expect.poll(() => screen.queryByText('Uy')).toBeNull()
  })

  it.each([
    ['a Telegram customer', { ...card, managedByCook: false }, undefined],
    ['an admin acting as the cook', card, { cookName: 'Malika opa', readOnly: false, expiresAt: '2099-01-01T00:00:00Z', end: async () => {} }],
  ])('has no remove button for %s', async (_, detail, impersonation) => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': detail })
    renderCook(api, { name: 'customer', id: 1 }, { impersonation: impersonation as never })

    expect(await screen.findByText('Uy')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /o'chirish/ })).not.toBeInTheDocument()
  })
})
