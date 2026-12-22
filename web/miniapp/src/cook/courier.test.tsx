import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { MenuSummary } from '../api/types.ts'
import { menu } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import type { CookCourierLink, CookCourierLinks } from './courierTypes.ts'
import type { Impersonation } from './impersonation.ts'

const opened = vi.hoisted(() => ({ links: [] as string[], shared: [] as string[] }))
vi.mock('../telegram/sdk.ts', async (original) => ({
  ...(await original<typeof import('../telegram/sdk.ts')>()),
  openExternalLink: (url: string) => {
    opened.links.push(url)
    return true
  },
  shareTelegramLink: (url: string) => {
    opened.shared.push(url)
    return true
  },
}))

const url = 'https://app.preppa.uz/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9'

/** The owner's write session of "Oshpaz nomidan kirish" (step 14). */
const writing: Impersonation = { cookName: 'Malika opa', canWrite: true, expiresAt: '2099-01-01T00:00:00Z', end: () => Promise.resolve() }

function link(overrides: Partial<CookCourierLink> = {}): CookCourierLink {
  return {
    id: 7, courierName: 'Jasur', state: 'active', url, addressIds: [3], createdAt: '2026-12-05T07:00:00Z', expiresAt: '2026-12-06T07:00:00Z',
    startedAt: '2026-12-05T07:30:00Z', expected: 105_000, marked: 70_000, pending: 35_000, confirmed: 35_000, difference: 35_000, cookMarked: 0,
    payments: [
      { id: 51, orderId: 101, addressId: 3, customerName: 'Dilnoza', amount: 35_000, status: 'pending', createdAt: '2026-12-05T08:00:00Z' },
      { id: 52, orderId: 102, addressId: 3, customerName: 'Sardor', amount: 35_000, status: 'confirmed', createdAt: '2026-12-05T08:01:00Z' },
    ],
    ...overrides,
  }
}

function links(overrides: Partial<CookCourierLinks> = {}): CookCourierLinks {
  return {
    addresses: [
      { id: 3, kind: 'shared', title: 'IT Park', orders: 3, cash: 70_000, linkId: 7, hidden: false },
      { id: 30, kind: 'personal', title: 'Aziz (Uy)', orders: 1, cash: 35_000, linkId: null, hidden: false },
    ],
    links: [link()],
    ...overrides,
  }
}

const summary: MenuSummary = {
  menuId: 5, date: '2026-12-05', status: 'closed', final: true, orders: 1, total: 35_000,
  kitchen: [{ dishId: 1, name: 'Plov', qty: 1, sources: [] }],
  sets: [],
  addresses: [{
    addressId: 3, name: 'IT Park', kind: 'shared', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null,
    landmark: null, note: null, contactName: null, contactPhone: null, orders: 1, total: 35_000, cash: 35_000, packing: [],
  }],
}

describe('cook: Kuryer screen', () => {
  it('before the close, the summary says where the courier link will appear, with the deadline time', async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5/summary': { ...summary, status: 'open', final: false },
      'GET /api/cook/menus/5': menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }),
    })
    renderCook(api, { name: 'summary', menuId: 5 })

    expect(await screen.findByText('Kuryer havolasi menyu 11:00 da yopilgach shu yerda chiqadi')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Kuryerga havola' })).not.toBeInTheDocument()
  })

  it('after the close, the hint is gone and the button is there', async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5/summary': summary,
      'GET /api/cook/menus/5': menu({ status: 'closed' }),
    })
    renderCook(api, { name: 'summary', menuId: 5 })

    expect(await screen.findByRole('button', { name: 'Kuryerga havola' })).toBeInTheDocument()
    expect(screen.queryByText(/shu yerda chiqadi/)).not.toBeInTheDocument()
  })

  it('"Xulosa" of a closed menu opens the courier screen', async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5/summary': summary,
      'GET /api/cook/menus/5/courier-links': links(),
      'GET /api/cook/settings': { displayName: 'Malika opa' },
    })
    renderCook(api, { name: 'summary', menuId: 5 })

    await userEvent.click(await screen.findByRole('button', { name: 'Kuryerga havola' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Kuryer' })).toBeInTheDocument()
  })

  it('a link card: state, share, revoke; the reconciliation and the pending cash', async () => {
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5/courier-links': links(),
      'GET /api/cook/settings': { displayName: 'Malika opa' },
      'POST /api/cook/courier-links/7/revoke': link({ state: 'revoked', url: null }),
      'POST /api/cook/courier-payments/51/confirm': links(),
      'POST /api/cook/courier-payments/51/reject': links(),
    })
    renderCook(api, { name: 'courier', menuId: 5 })

    const card = await screen.findByRole('region', { name: 'Jasur' })
    expect(within(card).getByText('Faol')).toBeInTheDocument()
    expect(within(card).getByText(/Yo'lga chiqdi: 12:30/)).toBeInTheDocument()
    expect(within(card).getByText("Olinishi kerak: 105 000 so'm")).toBeInTheDocument()
    expect(within(card).getByText("Kuryer belgilagan: 70 000 so'm")).toBeInTheDocument()
    expect(within(card).getByText("Farq: 35 000 so'm")).toBeInTheDocument()
    expect(within(card).getByText("Kutilmoqda: 35 000 so'm")).toBeInTheDocument()
    expect(within(card).getByText("Tasdiqlangan: 35 000 so'm")).toBeInTheDocument()

    await userEvent.click(within(card).getByRole('button', { name: 'Ulashish' }))
    expect(opened.shared).toEqual([url])

    await userEvent.click(within(card).getByRole('button', { name: 'Tasdiqlash: Dilnoza' }))
    await waitFor(() => expect(calls.find((call) => call.path === '/api/cook/courier-payments/51/confirm')?.body).toEqual({ amount: 35_000 }))
    await userEvent.click(within(card).getByRole('button', { name: 'Rad etish: Dilnoza' }))
    await userEvent.click(within(card).getByRole('button', { name: 'Ha, rad etish' }))
    await waitFor(() => expect(calls.some((call) => call.path === '/api/cook/courier-payments/51/reject')).toBe(true))
    expect(within(card).queryByRole('button', { name: 'Tasdiqlash: Sardor' })).not.toBeInTheDocument()

    await userEvent.click(within(card).getByRole('button', { name: 'Havolani bekor qilish' }))
    await userEvent.click(within(card).getByRole('button', { name: 'Ha, bekor qilish' }))
    await waitFor(() => expect(calls.some((call) => call.path === '/api/cook/courier-links/7/revoke')).toBe(true))
  })

  it('warns about a stop on no link and creates a link for the chosen stops', async () => {
    const created = link({ id: 8, courierName: 'Bekzod', addressIds: [30], payments: [], startedAt: null })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5/courier-links': links(),
      'GET /api/cook/settings': { displayName: 'Malika opa' },
      'POST /api/cook/menus/5/courier-links': created,
    })
    renderCook(api, { name: 'courier', menuId: 5 })

    expect(await screen.findByText("Hech bir havolada yo'q: Aziz (Uy)")).toBeInTheDocument()
    const form = screen.getByRole('region', { name: 'Yangi havola' })
    expect(within(form).getByRole('checkbox', { name: /IT Park/ })).toBeDisabled()
    await userEvent.click(within(form).getByRole('checkbox', { name: /Aziz \(Uy\)/ }))
    await userEvent.type(within(form).getByLabelText('Kuryer ismi (ixtiyoriy)'), 'Bekzod')
    await userEvent.click(within(form).getByRole('button', { name: 'Havola yaratish' }))

    await waitFor(() => expect(calls.find((call) => call.method === 'POST')).toEqual({
      method: 'POST', path: '/api/cook/menus/5/courier-links', body: { courierName: 'Bekzod', addressIds: [30] },
    }))
  })

  it('"O\'zim yetkazaman": a link in the cook\'s name for the free stops, opened at once', async () => {
    const created = link({ id: 9, courierName: 'Malika opa', addressIds: [30], payments: [] })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5/courier-links': links(),
      'GET /api/cook/settings': { displayName: 'Malika opa' },
      'POST /api/cook/menus/5/courier-links': created,
    })
    opened.links.length = 0
    renderCook(api, { name: 'courier', menuId: 5 })

    await userEvent.click(await screen.findByRole('button', { name: "O'zim yetkazaman" }))

    await waitFor(() => expect(opened.links).toEqual([url]))
    expect(calls.find((call) => call.method === 'POST')!.body).toEqual({ courierName: 'Malika opa', addressIds: [30] })
  })

  it('a refusal in words: the order now owes less than the courier entered', async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5/courier-links': links(),
      'GET /api/cook/settings': { displayName: 'Malika opa' },
      'POST /api/cook/courier-payments/51/confirm': () => { throw new ApiError(409, { code: 'courier_payment_exceeds_debt', maxAmount: 5000 }) },
    })
    renderCook(api, { name: 'courier', menuId: 5 })
    const card = await screen.findByRole('region', { name: 'Jasur' })

    await userEvent.click(within(card).getByRole('button', { name: 'Tasdiqlash: Dilnoza' }))

    expect(await within(card).findByText(/Buyurtmaning qoldig'i kuryer kiritganidan kam/)).toBeInTheDocument()
  })

  describe('what the cook confirms is what the screen shows', () => {
    const dilnoza = { id: 51, orderId: 101, addressId: 3, customerName: 'Dilnoza', amount: 35_000, status: 'pending', createdAt: '2026-12-05T08:00:00Z' } as const
    const kamola = { id: 53, orderId: 103, addressId: 3, customerName: 'Kamola', amount: 12_000, status: 'pending', createdAt: '2026-12-05T08:02:00Z' } as const
    const confirmAll = '/api/cook/courier-links/7/payments/confirm-all'

    /** The screen of link 7, whose payments the "server" may change (`rows.now`) between two reads. */
    async function open(payments: CookCourierLink['payments'], routes: Record<string, unknown>) {
      const rows = { now: payments }
      const { api, calls } = fakeApi({
        'GET /api/cook/menus/5/courier-links': () => links({ links: [link({ payments: rows.now })] }),
        'GET /api/cook/settings': { displayName: 'Malika opa' },
        ...routes,
      })
      renderCook(api, { name: 'courier', menuId: 5 })
      return { rows, calls, card: await screen.findByRole('region', { name: 'Jasur' }) }
    }

    it('the courier corrected the sum meanwhile: the row shows the new one and says what changed', async () => {
      const { rows, calls, card } = await open([dilnoza], {
        'POST /api/cook/courier-payments/51/confirm': (body: unknown) => {
          if ((body as { amount: number }).amount !== 95_000) {
            rows.now = [{ ...dilnoza, amount: 95_000 }]
            throw new ApiError(409, { code: 'amount_changed', amount: 95_000, paymentId: 51 })
          }
          rows.now = [{ ...dilnoza, amount: 95_000, status: 'confirmed' }]
          return links()
        },
      })

      await userEvent.click(within(card).getByRole('button', { name: 'Tasdiqlash: Dilnoza' }))
      expect(await within(card).findByRole('alert')).toHaveTextContent("Summa o'zgardi: 35 000 → 95 000 so'm")
      expect(within(card).getByText("Dilnoza: 95 000 so'm")).toBeInTheDocument()

      await userEvent.click(within(card).getByRole('button', { name: 'Tasdiqlash: Dilnoza' }))
      await waitFor(() => expect(within(card).queryByRole('button', { name: 'Tasdiqlash: Dilnoza' })).not.toBeInTheDocument())
      expect(calls.filter((call) => call.method === 'POST').map((call) => call.body)).toEqual([{ amount: 35_000 }, { amount: 95_000 }])
      expect(within(card).queryByRole('alert')).not.toBeInTheDocument()
    })

    it.each([
      ['confirming', 'Tasdiqlash: Dilnoza', null, '/confirm'],
      ['rejecting', 'Rad etish: Dilnoza', 'Ha, rad etish', '/reject'],
    ])('%s a payment that is gone takes it off the list and says so', async (_, first, second, action) => {
      const { rows, card } = await open([dilnoza, kamola], {
        [`POST /api/cook/courier-payments/51${action}`]: () => {
          rows.now = [kamola]
          throw new ApiError(404, { code: 'not_found' })
        },
      })

      await userEvent.click(within(card).getByRole('button', { name: first }))
      if (second) await userEvent.click(within(card).getByRole('button', { name: second }))

      expect(await within(card).findByRole('alert')).toHaveTextContent("Dilnoza. Bu to'lov endi yo'q")
      expect(within(card).queryByText(/^Dilnoza: /)).not.toBeInTheDocument()
      expect(within(card).getByText("Kamola: 12 000 so'm")).toBeInTheDocument()
    })

    it('"Hammasini tasdiqlash" sends every payment with its sum', async () => {
      const { rows, calls, card } = await open([dilnoza, kamola], {
        [`POST ${confirmAll}`]: () => {
          rows.now = [{ ...dilnoza, status: 'confirmed' }, { ...kamola, status: 'confirmed' }]
          return { results: [{ paymentId: 51, code: null, maxAmount: null }, { paymentId: 53, code: null, maxAmount: null }] }
        },
      })

      await userEvent.click(within(card).getByRole('button', { name: 'Hammasini tasdiqlash' }))

      await waitFor(() => expect(within(card).queryByRole('button', { name: 'Hammasini tasdiqlash' })).not.toBeInTheDocument())
      expect(calls.find((call) => call.path === confirmAll)?.body).toEqual({ payments: [{ id: 51, amount: 35_000 }, { id: 53, amount: 12_000 }] })
      expect(within(card).queryByRole('alert')).not.toBeInTheDocument()
    })

    it.each([
      ['a sum changed', [dilnoza, { ...kamola, amount: 15_000 }], { code: 'amount_changed', amount: 15_000, paymentId: 53 }, "Kamola. Summa o'zgardi: 12 000 → 15 000 so'm. Hech biri tasdiqlanmadi"],
      ['a payment is gone', [dilnoza], { code: 'amount_changed', amount: null, paymentId: 53 }, "Kamola. Bu to'lov endi yo'q. Hech biri tasdiqlanmadi"],
      [
        'an order owes less now', [dilnoza, kamola], { code: 'courier_payment_exceeds_debt', maxAmount: 5000, paymentId: 53 },
        "Kamola. Buyurtmaning qoldig'i kuryer kiritganidan kam: rad eting va qo'lda kiriting. Hech biri tasdiqlanmadi",
      ],
    ])('"Hammasini tasdiqlash" when %s: names whose it is, none is confirmed', async (_, after, problem, words) => {
      const { rows, card } = await open([dilnoza, kamola], {
        [`POST ${confirmAll}`]: () => {
          rows.now = [...after]
          throw new ApiError(409, problem)
        },
      })

      await userEvent.click(within(card).getByRole('button', { name: 'Hammasini tasdiqlash' }))

      expect(await within(card).findByRole('alert')).toHaveTextContent(words)
      for (const payment of after) {
        expect(within(card).getByRole('button', { name: `Tasdiqlash: ${payment.customerName}` })).toBeEnabled()
        expect(within(card).getByText(`${payment.customerName}: ${payment.amount / 1000} 000 so'm`)).toBeInTheDocument()
      }
    })

    it('"Hammasini tasdiqlash" without an answer says so in the usual words', async () => {
      const { card } = await open([dilnoza, kamola], { [`POST ${confirmAll}`]: () => { throw new NetworkError() } })

      await userEvent.click(within(card).getByRole('button', { name: 'Hammasini tasdiqlash' }))

      expect(await within(card).findByRole('alert')).toHaveTextContent("Xatolik yuz berdi. Qaytadan urinib ko'ring.")
    })
  })

  it('an admin acting as the cook gets no courier link: no new link, share, copy or revoke; the cash and the reconciliation stay', async () => {
    // The server sends such a session no URL and only the customer of a personal stop; the panel offers no link either.
    const seen = links({
      addresses: [
        { id: 3, kind: 'shared', title: 'IT Park', orders: 3, cash: 70_000, linkId: 7, hidden: false },
        { id: 30, kind: 'personal', title: 'Aziz', orders: 1, cash: 35_000, linkId: null, hidden: true },
      ],
    })
    const { api, calls } = fakeApi({ 'GET /api/cook/menus/5/courier-links': seen, 'POST /api/cook/courier-payments/51/confirm': seen })
    renderCook(api, { name: 'courier', menuId: 5 }, { impersonation: writing })

    const card = await screen.findByRole('region', { name: 'Jasur' })
    expect(within(card).getByText("Olinishi kerak: 105 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Hech bir havolada yo'q: Aziz (Shaxsiy manzil)")).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Yangi havola' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Havola yaratish' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "O'zim yetkazaman" })).not.toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Ulashish' })).not.toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Nusxalash' })).not.toBeInTheDocument()
    expect(within(card).queryByRole('button', { name: 'Havolani bekor qilish' })).not.toBeInTheDocument()

    await userEvent.click(within(card).getByRole('button', { name: 'Tasdiqlash: Dilnoza' }))
    await waitFor(() => expect(calls.some((call) => call.path === '/api/cook/courier-payments/51/confirm')).toBe(true))
    expect(calls.filter((call) => call.path.includes('courier-links') && call.method === 'POST')).toEqual([])
  })

  it('every button is a 44 px tap target', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus/5/courier-links': links(), 'GET /api/cook/settings': { displayName: 'Malika opa' } })
    renderCook(api, { name: 'courier', menuId: 5 })
    await screen.findByRole('region', { name: 'Jasur' })

    for (const control of screen.getByRole('main').querySelectorAll('button, a')) {
      expect(control.className, control.textContent ?? '').toMatch(/min-h-11/)
    }
  })
})
