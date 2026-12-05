import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookCustomerRow } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const row = (patch: Partial<CookCustomerRow>): CookCustomerRow => ({
  id: 1, userId: 1, firstName: 'Dilnoza', phone: '+998901112233', addressId: null, managedByCook: false,
  debt: 0, ledgerBalance: 0, openCreditOrders: 0, creditLimit: null, canMessage: true, ...patch,
})

const dilnoza = row({ id: 1, firstName: 'Dilnoza', debt: 85_000, ledgerBalance: -50_000, openCreditOrders: 35_000, creditLimit: 200_000 })
const anvar = row({ id: 2, firstName: 'Anvar', phone: null, debt: 0 })

describe('Mijozlar va qarzlar', () => {
  it("is the first row in Ko'proq", async () => {
    const { api } = fakeApi({})
    renderCook(api, { name: 'more' })
    const first = await screen.findByRole('button', { name: 'Mijozlar va qarzlar' })
    const list = first.closest('ul')!
    expect(within(list).getAllByRole('button')[0]).toBe(first)
  })

  it('lists debtors first with the debt on the right and the limit in small text', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [dilnoza, anvar] })
    renderCook(api, { name: 'customers' })

    const buttons = within(await screen.findByRole('list', { name: 'Mijozlar va qarzlar' })).getAllByRole('button')
    expect(buttons[0]).toHaveTextContent('Dilnoza')
    expect(buttons[0]).toHaveTextContent("85 000 so'm")
    expect(buttons[0]).toHaveTextContent("Limit: 200 000 so'm")
    expect(buttons[0]).toHaveTextContent('+998901112233')
    expect(buttons[1]).toHaveTextContent('Anvar')
    expect(buttons[1]).toHaveTextContent('—')
  })

  it('searches and filters on the server', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/customers?sort=debt': [dilnoza, anvar],
      'GET /api/cook/customers?sort=debt&query=dil': [dilnoza],
      'GET /api/cook/customers?sort=debt&query=dil&debtOnly=true': [dilnoza],
    })
    renderCook(api, { name: 'customers' })
    await screen.findByText('Anvar')

    await user.type(screen.getByLabelText('Ism yoki telefon'), 'dil')
    await user.click(screen.getByRole('checkbox', { name: 'Faqat qarzdorlar' }))

    expect(await screen.findByText('Dilnoza')).toBeInTheDocument()
    expect(calls.map((call) => call.path)).toContain('/api/cook/customers?sort=debt&query=dil&debtOnly=true')
  })

  it('shows the empty and error states', async () => {
    const empty = fakeApi({ 'GET /api/cook/customers?sort=debt': [] })
    const { unmount } = renderCook(empty.api, { name: 'customers' })
    expect(await screen.findByText("Mijozlar hali yo'q")).toBeInTheDocument()
    unmount()

    const failing = fakeApi({
      'GET /api/cook/customers?sort=debt': () => {
        throw new ApiError(500, {})
      },
    })
    renderCook(failing.api, { name: 'customers' })
    expect(await screen.findByRole('alert')).toBeInTheDocument()
  })
})
