import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookReport, ReportBucket } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const bucket = (start: string, end: string, patch: Partial<ReportBucket> = {}): ReportBucket => ({
  start, end, orders: 0, sales: 0, received: 0, refunded: 0, net: 0, ...patch,
})

const days = Array.from({ length: 14 }, (_, index) => {
  const day = `2026-12-${String(index + 1).padStart(2, '0')}`
  return bucket(day, day)
})
days[13] = bucket('2026-12-14', '2026-12-14', { orders: 4, sales: 150_000, received: 90_000, refunded: 0, net: 90_000 })
days[12] = bucket('2026-12-13', '2026-12-13', { orders: 2, sales: 70_000, received: 20_000, refunded: 30_000, net: -10_000 })

const report = (patch: Partial<CookReport> = {}): CookReport => ({
  granularity: 'day',
  today: '2026-12-14',
  buckets: days,
  selected: days[13]!,
  averageCheck: 37_500,
  dishes: [
    { dishId: 1, name: 'Plov', qty: 5, total: 150_000 },
    { dishId: 2, name: 'Salat', qty: 2, total: 24_000 },
  ],
  addresses: [
    { addressId: 3, name: 'IT Park', personal: false, orders: 3, total: 110_000 },
    { addressId: null, name: null, personal: true, orders: 1, total: 40_000 },
    { addressId: null, name: null, personal: false, pickup: true, orders: 1, total: 30_000 },
  ],
  unpaid: { total: 50_000, ledgerDebt: 50_000, customers: 2 },
  ...patch,
})

const weeks = [bucket('2026-12-07', '2026-12-13', { orders: 9, sales: 300_000, net: 250_000, received: 260_000, refunded: 10_000 }), bucket('2026-12-14', '2026-12-20', { orders: 4, sales: 150_000, net: 90_000, received: 90_000 })]

describe('Hisobotlar', () => {
  it("is the second row in Ko'proq, under Mijozlar", async () => {
    const { api } = fakeApi({})
    renderCook(api, { name: 'more' })
    const row = await screen.findByRole('button', { name: 'Hisobotlar' })
    expect(within(row.closest('ul')!).getAllByRole('button')[1]).toBe(row)
  })

  it("shows today's sales, money, orders and average check, the dishes, addresses and unpaid", async () => {
    const { api, calls } = fakeApi({ 'GET /api/cook/reports?granularity=day': report() })
    renderCook(api, { name: 'reports' })

    const summary = await screen.findByRole('region', { name: '14-dekabr' })
    expect(within(summary).getByText("150 000 so'm")).toBeInTheDocument()
    expect(within(summary).getByText('Tushum').parentElement).toHaveTextContent('90 000')
    expect(within(summary).getByText('Buyurtmalar').parentElement).toHaveTextContent('4')
    expect(within(summary).getByText("O'rtacha chek").parentElement).toHaveTextContent('37 500')
    expect(within(summary).queryByText(/qaytarilgan/)).not.toBeInTheDocument() // nothing refunded today

    const dishes = screen.getByRole('list', { name: "Eng ko'p sotilgan taomlar" })
    expect(within(dishes).getAllByRole('listitem')[0]).toHaveTextContent("Plov5 ta · 150 000 so'm")
    const addresses = screen.getByRole('list', { name: 'Manzillar' })
    expect(within(addresses).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      "IT Park3 ta buyurtma · 110 000 so'm",
      "Shaxsiy manzillar1 ta buyurtma · 40 000 so'm",
      "Olib ketish1 ta buyurtma · 30 000 so'm", // step 19: pickup orders have no address, a row of their own
    ])
    expect(screen.getByRole('button', { name: /To'lanmagan summa/ })).toHaveTextContent("50 000 so'm")
    // One report request (the panel also reads the cook's settings for its language).
    expect(calls.filter((call) => call.path.startsWith('/api/cook/reports'))).toHaveLength(1)
  })

  it('the chart is decoration; periods are picked by 44 px rows, newest first, and the lists follow', async () => {
    const user = userEvent.setup()
    const older = report({
      selected: days[12]!,
      averageCheck: 35_000,
      dishes: [{ dishId: 2, name: 'Salat', qty: 3, total: 36_000 }],
      addresses: [],
    })
    const { api, calls } = fakeApi({
      'GET /api/cook/reports?granularity=day': report(),
      'GET /api/cook/reports?granularity=day&anchor=2026-12-13': older,
    })
    const { container } = renderCook(api, { name: 'reports' })
    await screen.findByRole('region', { name: '14-dekabr' })

    expect(container.querySelector('[data-chart]')).toHaveAttribute('aria-hidden', 'true')
    const periods = within(screen.getByRole('list', { name: 'Davrlar' })).getAllByRole('button')
    expect(periods).toHaveLength(14)
    expect(periods[0]).toHaveTextContent('14-dekabr')
    expect(periods[0]).toHaveAttribute('aria-pressed', 'true')
    expect(periods[0]!.className).toContain('min-h-11')

    await user.click(periods[1]!)

    const summary = await screen.findByRole('region', { name: '13-dekabr' })
    expect(calls.at(-1)?.path).toBe('/api/cook/reports?granularity=day&anchor=2026-12-13')
    // A refund day: the money is negative and shown as such, with what came in and went out.
    expect(within(summary).getByText('Tushum').parentElement).toHaveTextContent("−10 000")
    expect(within(summary).getByText("Olingan 20 000 so'm, qaytarilgan 30 000 so'm")).toBeInTheDocument()
    expect(periods[1]).toHaveTextContent("Tushum: −10 000 so'm")
    expect(within(screen.getByRole('list', { name: "Eng ko'p sotilgan taomlar" })).getByText('Salat')).toBeInTheDocument()
    expect(screen.getAllByText("Bu davrda buyurtma yo'q").length).toBeGreaterThan(0) // no addresses that day
  })

  it('switches to weeks and months, back to the current period', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/reports?granularity=day': report(),
      'GET /api/cook/reports?granularity=week': report({ granularity: 'week', buckets: weeks, selected: weeks[1]! }),
      'GET /api/cook/reports?granularity=month': report({
        granularity: 'month', buckets: [bucket('2026-12-01', '2026-12-31', { sales: 450_000 })], selected: bucket('2026-12-01', '2026-12-31', { sales: 450_000 }),
      }),
    })
    renderCook(api, { name: 'reports' })
    await screen.findByRole('region', { name: '14-dekabr' })

    await user.click(screen.getByRole('radio', { name: 'Hafta' }))
    expect(await screen.findByRole('region', { name: '14–20-dekabr' })).toBeInTheDocument()
    await user.click(screen.getByRole('radio', { name: 'Oy' }))
    expect(await screen.findByRole('region', { name: 'dekabr 2026' })).toHaveTextContent("450 000 so'm")
    expect(calls.map((call) => call.path).filter((path) => path.startsWith('/api/cook/reports'))).toEqual([
      '/api/cook/reports?granularity=day',
      '/api/cook/reports?granularity=week',
      '/api/cook/reports?granularity=month',
    ])
  })

  it('opens Mijozlar from the unpaid row', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/reports?granularity=day': report(), 'GET /api/cook/customers?sort=debt': [] })
    renderCook(api, { name: 'reports' })

    await user.click(await screen.findByRole('button', { name: /To'lanmagan summa/ }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Mijozlar' })).toBeInTheDocument()
  })

  it('an empty cook sees zeros and a calm empty text, not an error', async () => {
    const empty = report({ selected: days[0]!, buckets: days.map((day) => ({ ...day, orders: 0, sales: 0, received: 0, refunded: 0, net: 0 })), averageCheck: 0, dishes: [], addresses: [], unpaid: { total: 0, ledgerDebt: 0, customers: 0 } })
    const { api } = fakeApi({ 'GET /api/cook/reports?granularity=day': { ...empty, selected: empty.buckets[13] } })
    renderCook(api, { name: 'reports' })

    const summary = await screen.findByRole('region', { name: '14-dekabr' })
    expect(within(summary).getAllByText("0 so'm").length).toBeGreaterThan(0)
    expect(screen.getAllByText("Bu davrda buyurtma yo'q")).toHaveLength(2)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('shows loading, then a refusal with retry', async () => {
    const user = userEvent.setup()
    let fail = true
    const { api } = fakeApi({
      'GET /api/cook/reports?granularity=day': () => {
        if (fail) throw new ApiError(500, {})
        return report()
      },
    })
    renderCook(api, { name: 'reports' })

    expect(await screen.findByRole('alert')).toBeInTheDocument()
    fail = false
    await user.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))
    expect(await screen.findByRole('region', { name: '14-dekabr' })).toBeInTheDocument()
  })

  it('in Russian', async () => {
    const { setLanguage } = await import('../i18n/index.ts')
    setLanguage('ru')
    try {
      const { api } = fakeApi({ 'GET /api/cook/reports?granularity=day': report() })
      renderCook(api, { name: 'reports' })
      expect(await screen.findByRole('region', { name: '14 декабря' })).toHaveTextContent('Поступления')
      expect(screen.getByRole('list', { name: 'Адреса' })).toHaveTextContent('Личные адреса')
    } finally {
      setLanguage(null)
    }
  })

  it('the chart card says so when no period has a sale, instead of an empty box with dashes', async () => {
    const quiet = days.map((day) => bucket(day.start, day.end))
    const { api } = fakeApi({
      'GET /api/cook/reports?granularity=day': report({ buckets: quiet, selected: quiet[13]!, averageCheck: 0, dishes: [], addresses: [] }),
    })
    const { container } = renderCook(api, { name: 'reports' })
    await screen.findByRole('region', { name: '14-dekabr' })

    expect(screen.getByText("Bu davrda sotuv yo'q")).toBeInTheDocument()
    expect(container.querySelectorAll('[data-chart] > div')).toHaveLength(0) // no bars
    expect(container.querySelector('[data-chart]')).toHaveClass('py-4') // a low card, not the 96 px chart
  })

  it('the chart still draws its bars when there are sales', async () => {
    const { api } = fakeApi({ 'GET /api/cook/reports?granularity=day': report() })
    const { container } = renderCook(api, { name: 'reports' })
    await screen.findByRole('region', { name: '14-dekabr' })

    expect(screen.queryByText("Bu davrda sotuv yo'q")).not.toBeInTheDocument()
    expect(container.querySelectorAll('[data-chart] > div')).toHaveLength(14)
  })
})
