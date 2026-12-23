import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookCustomerRow } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const row = (patch: Partial<CookCustomerRow>): CookCustomerRow => ({
  id: 1, userId: 1, firstName: 'Dilnoza', phone: '+998901112233', addressId: null, managedByCook: false,
  debt: 0, ledgerBalance: 0, canMessage: true, addressName: null, orderCount: 0, lastOrderDate: null, ...patch,
})

const dilnoza = row({ id: 1, firstName: 'Dilnoza Karimova', debt: 85_000, ledgerBalance: -85_000, addressName: 'IT Park', orderCount: 14, lastOrderDate: '2026-12-08' })
const jasur = row({ id: 2, firstName: 'Jasur', debt: 35_000, ledgerBalance: -35_000, addressName: 'Uy', orderCount: 6, lastOrderDate: '2026-12-04' })
const madina = row({ id: 3, firstName: 'Madina', addressName: 'Kapitalbank', orderCount: 21, lastOrderDate: '2026-12-09' })
const anvar = row({ id: 4, firstName: 'Anvar', phone: null })
const all = [dilnoza, jasur, madina, anvar]

const list = () => screen.findByRole('list', { name: 'Mijozlar' })

describe('Mijozlar', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-12-09T10:30:00+05:00'))
  })
  afterEach(() => vi.useRealTimers())

  it("is the first row in Ko'proq", async () => {
    const { api } = fakeApi({})
    renderCook(api, { name: 'more' })
    const first = await screen.findByRole('button', { name: 'Mijozlar' })
    const list = first.closest('ul')!
    expect(within(list).getAllByRole('button')[0]).toBe(first)
  })

  it('shows the total unpaid, how many owe and how many customers there are', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': all })
    renderCook(api, { name: 'customers' })

    const hero = (await screen.findByText("Jami to'lanmagan")).closest('.rounded-card') as HTMLElement
    expect(hero).toHaveTextContent("120 000 so'm")
    expect(within(hero).getByText("To'lamaganlar").previousElementSibling).toHaveTextContent('2')
    expect(within(hero).getByText('Mijozlar').previousElementSibling).toHaveTextContent('4')
  })

  it('labels every row: name, address, orders, last order, and what is unpaid', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': all })
    renderCook(api, { name: 'customers' })

    const rows = within(await list()).getAllByRole('button')
    expect(rows).toHaveLength(4)
    expect(rows[0]).toHaveTextContent('DK')
    expect(rows[0]).toHaveTextContent('Dilnoza Karimova')
    expect(rows[0]).toHaveTextContent('IT Park')
    expect(rows[0]).toHaveTextContent('14 ta buyurtma · oxirgi: kecha')
    expect(rows[0]).toHaveTextContent("To'lanmagan85 000 so'm")
    expect(rows[1]).toHaveTextContent('Uy')
    expect(rows[1]).toHaveTextContent('6 ta buyurtma · oxirgi: 4-dek')
    expect(rows[2]).toHaveTextContent('21 ta buyurtma · oxirgi: bugun')
    expect(rows[2]).toHaveTextContent("To'langan")
    expect(rows[2]).not.toHaveTextContent("To'lanmagan")
    expect(rows[3]).toHaveTextContent('Hali buyurtma bermagan')
    expect(rows[3]).not.toHaveTextContent("To'langan")
    // The phone is on the customer card; the row has no phone and no bare "—".
    expect(rows[0]).not.toHaveTextContent('+998')
    expect(rows[3]).not.toHaveTextContent('—')
  })

  it('keeps the server order (the biggest unpaid first)', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': all })
    renderCook(api, { name: 'customers' })
    const names = within(await list()).getAllByRole('button').map((button) => button.textContent)
    expect(names[0]).toContain('Dilnoza')
    expect(names[3]).toContain('Anvar')
  })

  it('filters by chips that carry the counts, without a new request', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/customers?sort=debt': all })
    renderCook(api, { name: 'customers' })
    await list()

    const chips = screen.getByRole('group', { name: 'Mijozlarni saralash' })
    expect(within(chips).getByRole('button', { name: 'Hammasi 4' })).toHaveAttribute('aria-pressed', 'true')
    expect(within(chips).getByRole('button', { name: "To'lanmagan 2" })).toHaveAttribute('aria-pressed', 'false')
    expect(within(chips).getByRole('button', { name: "To'langan 1" })).toBeInTheDocument()

    await user.click(within(chips).getByRole('button', { name: "To'lanmagan 2" }))
    expect(within(await list()).getAllByRole('button').map((button) => button.textContent)).toEqual([
      expect.stringContaining('Dilnoza'),
      expect.stringContaining('Jasur'),
    ])
    expect(within(chips).getByRole('button', { name: "To'lanmagan 2" })).toHaveAttribute('aria-pressed', 'true')

    await user.click(within(chips).getByRole('button', { name: "To'langan 1" }))
    expect(within(await list()).getAllByRole('button').map((button) => button.textContent)).toEqual([expect.stringContaining('Madina')])

    await user.click(within(chips).getByRole('button', { name: 'Hammasi 4' }))
    expect(within(await list()).getAllByRole('button')).toHaveLength(4)
    expect(calls.filter((call) => call.path.startsWith('/api/cook/customers'))).toHaveLength(1)
  })

  it('says so when the chosen chip has nobody', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [madina, anvar] })
    renderCook(api, { name: 'customers' })
    await list()

    await user.click(screen.getByRole('button', { name: "To'lanmagan 0" }))

    expect(await screen.findByText("To'lanmagan summasi bor mijoz yo'q")).toBeInTheDocument()
  })

  it('does not say "no customers yet" on the paid chip when there are customers, only unpaid ones', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [dilnoza, jasur] })
    renderCook(api, { name: 'customers' })
    await list()

    await user.click(screen.getByRole('button', { name: "To'langan 0" }))

    expect(await screen.findByText("Hamma mijozlarda to'lanmagan summa bor")).toBeInTheDocument()
    expect(screen.queryByText("Mijozlar hali yo'q")).not.toBeInTheDocument()
  })

  it.each([
    ['who never ordered', anvar],
    ['whose order is on a menu still open', { ...madina, orderCount: 1, waitingOrders: 1 }],
  ])('and does not say that everybody owes when nobody is paid but there is one %s', async (_, other) => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [dilnoza, other] })
    renderCook(api, { name: 'customers' })
    await list()

    await user.click(screen.getByRole('button', { name: "To'langan 0" }))

    expect(await screen.findByText('Hech kim topilmadi')).toBeInTheDocument()
    expect(screen.queryByText("Hamma mijozlarda to'lanmagan summa bor")).not.toBeInTheDocument()
  })

  it('searches on the server, without the old debtOnly switch, and hides the totals while searching', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/customers?sort=debt': all,
      'GET /api/cook/customers?sort=debt&query=dil': [dilnoza],
    })
    renderCook(api, { name: 'customers' })
    await screen.findByText('Anvar')
    expect(screen.queryByRole('checkbox')).not.toBeInTheDocument()

    await user.type(screen.getByLabelText('Ism yoki telefon'), 'dil')

    const found = within(await list())
    expect(await found.findByText('Dilnoza Karimova')).toBeInTheDocument()
    expect(found.queryByText('Anvar')).not.toBeInTheDocument()
    expect(screen.queryByText("Jami to'lanmagan")).not.toBeInTheDocument()
    expect(calls.map((call) => call.path)).toContain('/api/cook/customers?sort=debt&query=dil')
    expect(calls.some((call) => call.path.includes('debtOnly'))).toBe(false)
  })

  it('opens the customer card from a row', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/customers?sort=debt': all,
      'GET /api/cook/customers/2/debt': {
        id: 2, firstName: 'Jasur', phone: null, managedByCook: false, canMessage: true, debt: 35_000, ledgerBalance: -35_000,
        addressName: 'Uy', orderCount: 6, lastOrderDate: '2026-12-04', unpaidOrders: [], payments: [], addresses: [],
      },
    })
    renderCook(api, { name: 'customers' })

    await user.click(await screen.findByRole('button', { name: /Jasur/ }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Jasur' })).toBeInTheDocument()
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
