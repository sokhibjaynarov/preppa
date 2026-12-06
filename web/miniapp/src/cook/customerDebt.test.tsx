import { screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookCustomerRow, CustomerDebtDetail, PaymentRecorded } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const card: CustomerDebtDetail = {
  id: 1, firstName: 'Dilnoza', phone: '+998901112233', managedByCook: false, canMessage: true, debtRemindersEnabled: true, creditLimit: null,
  debt: 85_000, ledgerBalance: -50_000, openCreditOrders: 35_000,
  unpaidOrders: [
    { orderId: 11, menuId: 3, menuDate: '2026-12-01', total: 35_000, paid: 0, remaining: 35_000 },
    { orderId: 12, menuId: 4, menuDate: '2026-12-02', total: 30_000, paid: 15_000, remaining: 15_000 },
  ],
  openOrders: [{ orderId: 13, menuId: 5, menuDate: '2026-12-05', total: 35_000 }],
  payments: [{ id: 7, amount: 15_000, method: 'cash', note: 'naqd', createdAt: '2026-12-03T07:00:00Z' }],
  addresses: [
    { id: 9, cookCustomerId: 1, active: true, name: 'Uy', addressText: 'Amir Temur 1', lat: 41.3, lng: 69.2, entrance: null, floor: '4', apartment: null, landmark: null, note: null, contactName: null, contactPhone: null, deliveryFee: null } as CustomerDebtDetail['addresses'][number],
  ],
}

const recorded: PaymentRecorded = {
  paymentId: 8, amount: 40_000, method: 'card', debt: 45_000,
  allocations: [
    { orderId: 11, menuDate: '2026-12-01', amount: 35_000, settles: true, remaining: 0 },
    { orderId: 12, menuDate: '2026-12-02', amount: 5_000, settles: false, remaining: 10_000 },
  ],
}

describe('Customer card', () => {
  it('opens from the list', async () => {
    const user = userEvent.setup()
    const row: CookCustomerRow = { id: 1, userId: 1, firstName: 'Dilnoza', phone: null, addressId: null, managedByCook: false, debt: 85_000, ledgerBalance: -50_000, openCreditOrders: 35_000, creditLimit: null, canMessage: true }
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [row], 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customers' })
    await user.click(await screen.findByRole('button', { name: /Dilnoza/ }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Dilnoza' })).toBeInTheDocument()
  })

  it('shows the debt parts, unpaid orders with what is left, addresses and payments', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customer', id: 1 })

    expect(await screen.findByText("85 000 so'm")).toBeInTheDocument()
    expect(screen.getByText('Yopilgan buyurtmalar').closest('li')).toHaveTextContent("50 000 so'm")
    expect(screen.getByText('Ochiq nasiya (qabul davom etmoqda)').closest('li')).toHaveTextContent("35 000 so'm")
    expect(screen.getByText('02.12.2026').closest('li')).toHaveTextContent("Jami 30 000, to'langan 15 000")
    expect(screen.getByText('02.12.2026').closest('li')).toHaveTextContent("15 000 so'm")
    expect(screen.getByText('Uy, 4-qavat')).toBeInTheDocument()
    expect(screen.getByText('03.12.2026 12:00 · naqd')).toBeInTheDocument()
  })

  it('records a payment with one request id, kept for a retry after a failure', async () => {
    const user = userEvent.setup()
    let attempt = 0
    const { api, calls } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/payments': () => {
        attempt += 1
        if (attempt === 1) throw new ApiError(500, {})
        return recorded
      },
    })
    renderCook(api, { name: 'customer', id: 1 })

    const amount = await screen.findByLabelText("Summa (so'm)")
    expect(amount).toHaveAttribute('inputmode', 'numeric')
    await user.type(amount, '40000')
    expect(amount).toHaveValue('40 000')
    await user.click(screen.getByRole('radio', { name: 'Karta' }))
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 40 000 so'm" }))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 40 000 so'm" }))

    expect(await screen.findByText("1 ta buyurtma to'landi, 1 tasi qisman")).toBeInTheDocument()
    const posts = calls.filter((call) => call.method === 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[0]!.body).toMatchObject({ amount: 40_000, method: 'card', note: null })
    expect((posts[1]!.body as { clientRequestId: string }).clientRequestId).toBe((posts[0]!.body as { clientRequestId: string }).clientRequestId)
    await waitFor(() => expect(calls.filter((call) => call.path === '/api/cook/customers/1/debt').length).toBeGreaterThan(1))
  })

  it('explains a payment over the debt', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/payments': () => {
        throw new ApiError(409, { code: 'payment_exceeds_debt', maxAmount: 50_000 })
      },
    })
    renderCook(api, { name: 'customer', id: 1 })
    await user.type(await screen.findByLabelText("Summa (so'm)"), '60000')
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 60 000 so'm" }))

    expect(await screen.findByRole('alert')).toHaveTextContent("To'lov qarzdan ko'p bo'lib qoldi")
    expect(screen.getByRole('alert')).toHaveTextContent("Ko'pi bilan 50 000 so'm")
  })

  it('saves the credit limit; empty means no limit', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/customers/1/debt': { ...card, creditLimit: 100_000 },
      'PATCH /api/cook/customers/1': (body: unknown) => ({ ...card, creditLimit: (body as { creditLimit: number | null }).creditLimit }),
    })
    renderCook(api, { name: 'customer', id: 1 })
    const limit = await screen.findByLabelText("Nasiya limiti (so'm)")
    expect(limit).toHaveValue('100 000')
    await user.clear(limit)
    await user.type(limit, '200000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Limit saqlandi')).toBeInTheDocument()

    await user.clear(limit)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    await waitFor(() => expect(calls.filter((call) => call.method === 'PATCH')).toHaveLength(2))
    expect(calls.filter((call) => call.method === 'PATCH').map((call) => call.body)).toEqual([{ creditLimit: 200_000 }, { creditLimit: null }])
  })

  it('sends the statement after a confirmation', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/statement': { text: 'Hisob', repeated: false },
    })
    renderCook(api, { name: 'customer', id: 1 })
    const ask = await screen.findByRole('button', { name: 'Hisob-kitob yuborish' })
    expect(ask.className).not.toMatch(/danger/) // sending is not a destructive action
    await user.click(ask)
    const confirm = screen.getByRole('button', { name: 'Ha, yuborish' })
    expect(confirm.className).not.toMatch(/danger/)
    expect(confirm.closest('[role=group]')?.className).not.toMatch(/danger/)
    await user.click(confirm)

    expect(await screen.findByText('Hisob-kitob yuborildi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ clientRequestId: expect.any(String) })
  })

  it('offers copying the text when the bot cannot write to the customer', async () => {
    const user = userEvent.setup()
    const writeText = vi.fn(() => Promise.resolve())
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    const { api } = fakeApi({
      'GET /api/cook/customers/1/debt': { ...card, canMessage: false },
      'GET /api/cook/customers/1/statement': { text: "Malika: hisob-kitob.\nJami qarz: 85 000 so'm.", debt: 85_000, canMessage: false },
    })
    renderCook(api, { name: 'customer', id: 1 })

    expect(await screen.findByRole('button', { name: 'Hisob-kitob yuborish' })).toBeDisabled()
    await user.click(screen.getByRole('button', { name: 'Matnni nusxalash' }))

    expect(await screen.findByText('Matn nusxalandi')).toBeInTheDocument()
    expect(writeText).toHaveBeenCalledWith("Malika: hisob-kitob.\nJami qarz: 85 000 so'm.")
  })

  it('says when the customer turned the weekly reminder off, and only then', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, debtRemindersEnabled: false } })
    const { unmount } = renderCook(api, { name: 'customer', id: 1 })

    expect(await screen.findByText("Haftalik eslatmani o'chirgan")).toBeInTheDocument()
    unmount()

    renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': card }).api, { name: 'customer', id: 1 })
    expect(await screen.findByText("85 000 so'm")).toBeInTheDocument()
    expect(screen.queryByText("Haftalik eslatmani o'chirgan")).not.toBeInTheDocument()
  })

  it('says in Russian that the customer turned the reminder off, not the cook', async () => {
    setLanguage('ru')
    try {
      renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, debtRemindersEnabled: false } }).api, { name: 'customer', id: 1 })
      expect(await screen.findByText('Клиент отключил еженедельное напоминание')).toBeInTheDocument()
    } finally {
      setLanguage(null)
    }
  })
})
