import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import type * as Api from '../api/contract.generated.ts'
import type { CookCustomerRow, CustomerDebtDetail } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const action = "Mijoz ma'lumotini o'chirish"
const row: CookCustomerRow = { id: 1, userId: 1, firstName: 'Dilnoza', phone: '+998901112233', addressId: null, managedByCook: true, debt: 0, ledgerBalance: 0, canMessage: false, addressName: null, orderCount: 3, lastOrderDate: '2026-12-08' }
const card: CustomerDebtDetail = {
  id: 1, firstName: 'Dilnoza', phone: '+998901112233', managedByCook: true, canMessage: false, debt: 0, ledgerBalance: 0, addressName: null,
  orderCount: 3, lastOrderDate: '2026-12-08', unpaidOrders: [], payments: [], addresses: [],
}
const impersonation = { cookName: 'Malika opa', canWrite: true, expiresAt: '2099-01-01T00:00:00Z', end: async () => {} }

describe("erasing a phone customer's data from their card", () => {
  afterEach(() => setLanguage(null))

  it('asks first, starting on "Yo\'q", then goes back to a list without them', async () => {
    const user = userEvent.setup()
    let erased = false
    const { api, calls } = fakeApi({
      'GET /api/cook/customers?sort=debt': () => (erased ? [] : [row]),
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/forget': () => {
        erased = true
        return undefined
      },
    })
    renderCook(api, { name: 'customers' })
    await user.click(await screen.findByRole('button', { name: /Dilnoza/ }))
    await user.click(await screen.findByRole('button', { name: action }))

    const question = screen.getByRole('group', { name: action })
    expect(question).toHaveTextContent("Ismi, telefoni, manzillari va izohlari o'chiriladi. Buyurtmalar tarixi ismsiz, summalari bilan qoladi. Qaytarib bo'lmaydi.")
    expect(within(question).getByRole('button', { name: "Yo'q" })).toHaveFocus()
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
    await user.click(within(question).getByRole('button', { name: "Ha, o'chirish" }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Mijozlar' })).toBeInTheDocument()
    expect(await screen.findByText("Mijoz ma'lumoti o'chirildi")).toBeInTheDocument()
    expect(screen.queryByText('Dilnoza')).not.toBeInTheDocument()
    // The card is not read again on the way: the server has no such customer any more.
    expect(calls.filter((call) => call.path === '/api/cook/customers/1/debt')).toHaveLength(1)
  })

  it('says what is still open, without the cook\'s own name', async () => {
    const user = userEvent.setup()
    const blockers: Api.ForgetBlocker[] = [
      { cook: 'Malika opa', kind: 'order', amount: null, date: '2026-12-24' },
      { cook: 'Malika opa', kind: 'unpaid', amount: 45_000, date: null },
      { cook: 'Malika opa', kind: 'courier_cash', amount: 35_000, date: null },
    ]
    const { api } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/forget': () => {
        throw new ApiError(409, { code: 'forget_blocked', cooks: ['Malika opa'], blockers })
      },
    })
    renderCook(api, { name: 'customer', id: 1 })
    await user.click(await screen.findByRole('button', { name: action }))
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Ma'lumotni hozircha o'chirib bo'lmaydi: avval ochiq ishlar yakunlanishi kerak")
    expect(within(alert).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      '24.12.2026 kungi buyurtma hali topshirilmagan',
      "45 000 so'm to'lanmagan",
      "kuryer olgan 35 000 so'm hali tasdiqlanmagan",
    ])
    expect(screen.getByRole('heading', { level: 1, name: 'Dilnoza' })).toBeInTheDocument()
  })

  it('says so when the customer came to Telegram meanwhile', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/forget': () => {
        throw new ApiError(409, { code: 'customer_has_telegram' })
      },
    })
    renderCook(api, { name: 'customer', id: 1 })
    await user.click(await screen.findByRole('button', { name: action }))
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Bu mijoz Telegram'dan foydalanadi: ma'lumotini o'zi o'chiradi")
  })

  it('a Telegram customer\'s card says that they do it themselves, and where', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, managedByCook: false } })
    renderCook(api, { name: 'customer', id: 1 })

    expect(await screen.findByText("Bu mijoz Telegram'dan foydalanadi: ma'lumotini o'zi o'chiradi (Profil → Ma'lumotlarimni o'chirish)")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: action })).not.toBeInTheDocument()
  })

  it.each([true, false])('is not offered to an admin acting as the cook (a phone customer: %s)', async (managedByCook) => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, managedByCook } })
    renderCook(api, { name: 'customer', id: 1 }, { impersonation })

    expect(await screen.findByRole('heading', { level: 1, name: 'Dilnoza' })).toBeInTheDocument()
    expect(await screen.findByText("To'lov hali yo'q")).toBeInTheDocument()
    expect(screen.queryByText(/o'chir/)).not.toBeInTheDocument()
  })
})
