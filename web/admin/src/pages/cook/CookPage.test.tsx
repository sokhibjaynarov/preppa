import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookDetail } from '../../api/types.ts'
import { formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { activity, cookDetail, invoice, plans } from '../../test/fixtures.ts'
import { json, mockApi, normalized, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

function cookRoutes(detail: CookDetail = cookDetail(), extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: `/api/admin/cooks/${detail.id}`, respond: () => json(detail) },
    { path: `/api/admin/cooks/${detail.id}/activity`, respond: () => json(activity) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('CookPage', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
  })

  it('shows the header and the "Umumiy" facts', async () => {
    mockApi(cookRoutes())
    renderApp('/cooks/5', 'support')

    expect(await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })).toBeInTheDocument()
    expect(screen.getByText(t('status.trial'))).toBeInTheDocument()
    expect(screen.getByRole('link', { name: new RegExp(t('cook.telegram', { username: 'dilnoza' })) })).toHaveAttribute(
      'href',
      'https://t.me/dilnoza',
    )
    expect(
      screen.getByRole('link', { name: new RegExp(t('cook.bot', { username: 'dilnoza_oshxona_bot' })) }),
    ).toHaveAttribute('href', 'https://t.me/dilnoza_oshxona_bot')
    expect(screen.getByRole('tab', { name: t('cook.tab.umumiy') })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByText('Chilonzor')).toBeInTheDocument()
  })

  it('switches to "Faollik" and shows the activity data', async () => {
    const { calls } = mockApi(cookRoutes())
    renderApp('/cooks/5')
    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
    expect(calls.some((call) => call.url.endsWith('/activity'))).toBe(false)

    fireEvent.click(screen.getByRole('tab', { name: t('cook.tab.faollik') }))

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.faollik') })
    expect(await within(panel).findByText(t('activity.uniqueCustomers'))).toBeInTheDocument()
    expect(within(panel).getByText('17')).toBeInTheDocument()
    expect(within(panel).getAllByText(normalized(formatMoney(40_000))).length).toBeGreaterThan(0)
    const menus = within(panel).getByRole('table', { name: t('activity.menus') })
    expect(within(menus).getByText(t('menuStatus.delivered'))).toBeInTheDocument()
    const dishes = within(panel).getByRole('table', { name: t('activity.topDishes') })
    expect(within(dishes).getByText('Palov')).toBeInTheDocument()
    expect(window.location.search).toBe('?tab=faollik')
    expect(screen.getByRole('tab', { name: t('cook.tab.faollik') })).toHaveAttribute('aria-selected', 'true')
  })

  it('shows Astryx’s own field marks in Uzbek, not English', async () => {
    mockApi(cookRoutes())
    renderApp('/cooks/5')
    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })

    expect((await screen.findAllByText('Ixtiyoriy')).length).toBeGreaterThan(0)
    expect(screen.getByText('Majburiy')).toBeInTheDocument()
    expect(screen.queryByText('Optional')).not.toBeInTheDocument()
    expect(screen.queryByText('Required')).not.toBeInTheDocument()
  })

  it('opens the tab named in the URL', async () => {
    mockApi(cookRoutes())
    renderApp('/cooks/5?tab=faollik')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.faollik') })
    expect(await within(panel).findByText('Palov')).toBeInTheDocument()
  })

  it('saves only the fields the owner changed', async () => {
    const saved = cookDetail({ status: 'active', planId: 2, planName: 'Pro', source: 'tanish', notes: 'Yangi izoh' })
    const { calls } = mockApi(
      cookRoutes(cookDetail(), [{ method: 'PUT', path: '/api/admin/cooks/5', respond: () => json(saved) }]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.edit.title') })

    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.source')) }), {
      target: { value: ' tanish ' },
    })
    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.notes')) }), {
      target: { value: 'Yangi izoh' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('cook.edit.save') }))

    await waitFor(() => expect(calls.some((call) => call.method === 'PUT')).toBe(true))
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      source: 'tanish',
      notes: 'Yangi izoh',
    })
    expect(await screen.findByText(t('status.active'))).toBeInTheDocument()
  })

  it('keeps what is typed while the save is on its way, and the next save sends it', async () => {
    let cook = cookDetail()
    let answer: (response: Response) => void = () => {}
    const { calls } = mockApi(
      cookRoutes(cook, [
        { path: '/api/admin/cooks/5', respond: () => json(cook) },
        { method: 'PUT', path: '/api/admin/cooks/5', respond: () => new Promise<Response>((resolve) => (answer = resolve)) },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = within(await screen.findByRole('form', { name: t('cook.edit.title') }))
    const source = form.getByRole('textbox', { name: new RegExp(t('cook.edit.source')) })
    const notes = form.getByRole('textbox', { name: new RegExp(t('cook.edit.notes')) })
    const puts = () => calls.filter((call) => call.method === 'PUT').map((call) => call.body)

    fireEvent.change(source, { target: { value: 'tanish' } })
    fireEvent.change(notes, { target: { value: 'Tushlik 12:30 da' } })
    fireEvent.click(form.getByRole('button', { name: t('cook.edit.save') }))
    await waitFor(() => expect(puts()).toEqual([{ source: 'tanish', notes: 'Tushlik 12:30 da' }]))
    fireEvent.change(notes, { target: { value: 'Tushlik 12:30 da, juma kuni yo‘q' } })
    cook = cookDetail({ source: 'tanish', notes: 'Tushlik 12:30 da' })
    answer(json(cook))
    await screen.findByText(t('cook.edit.saved'))

    expect(source).toHaveValue('tanish')
    expect(notes).toHaveValue('Tushlik 12:30 da, juma kuni yo‘q')
    fireEvent.click(form.getByRole('button', { name: t('cook.edit.save') }))
    await waitFor(() => expect(puts().at(1)).toEqual({ notes: 'Tushlik 12:30 da, juma kuni yo‘q' }))
  })

  it('sends null for an emptied source and notes', async () => {
    const { calls } = mockApi(
      cookRoutes(cookDetail(), [
        { method: 'PUT', path: '/api/admin/cooks/5', respond: () => json(cookDetail({ source: null, notes: null })) },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.edit.title') })

    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.source')) }), {
      target: { value: '' },
    })
    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.notes')) }), {
      target: { value: '   ' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('cook.edit.save') }))

    await waitFor(() =>
      expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
        source: null,
        notes: null,
      }),
    )
  })

  it('shows the server’s field errors next to the field', async () => {
    mockApi(
      cookRoutes(cookDetail(), [
        {
          method: 'PUT',
          path: '/api/admin/cooks/5',
          respond: () => problem(400, { source: ['Lowercase letters, digits and _ only, up to 32.'] }),
        },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.edit.title') })

    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.source')) }), {
      target: { value: 'OLX!' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('cook.edit.save') }))

    expect(await within(form).findByText(t('cook.edit.invalid'))).toBeInTheDocument()
    expect(within(form).getByText(t('common.serverRejected', { detail: 'Lowercase letters, digits and _ only, up to 32.' }))).toBeInTheDocument()
  })

  it('extends the trial for the owner', async () => {
    const { calls } = mockApi(
      cookRoutes(cookDetail(), [
        {
          method: 'POST',
          path: '/api/admin/cooks/5/extend-trial',
          respond: () => json(cookDetail({ trialEndsAt: '2026-12-17T19:00:00Z' })),
        },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.trial.title') })

    fireEvent.click(within(form).getByRole('button', { name: t('cook.trial.submit') }))

    await waitFor(() =>
      expect(calls.find((call) => call.url === '/api/admin/cooks/5/extend-trial')?.body).toEqual({ days: 7, expectedTrialEndsAt: '2026-12-10T19:00:00Z' }),
    )
  })

  it('hides "Sinovni uzaytirish" when the cook is not on trial', async () => {
    mockApi(cookRoutes(cookDetail({ status: 'active' })))
    renderApp('/cooks/5', 'owner')

    await screen.findByRole('form', { name: t('cook.edit.title') })
    expect(screen.queryByRole('form', { name: t('cook.trial.title') })).not.toBeInTheDocument()
  })

  it('shows "not found" for an unknown cook', async () => {
    mockApi([{ path: '/api/admin/plans', respond: () => json(plans) }])
    renderApp('/cooks/999')

    expect(await screen.findByRole('heading', { name: t('cook.notFound') })).toBeInTheDocument()
  })

  it('support has no "Billing" tab, and ?tab=billing falls back to "Umumiy"', async () => {
    const { calls } = mockApi(cookRoutes())
    renderApp('/cooks/5?tab=billing', 'support')

    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
    expect(screen.queryByRole('tab', { name: t('cook.tab.billing') })).not.toBeInTheDocument()
    expect(screen.getByRole('tab', { name: t('cook.tab.umumiy') })).toHaveAttribute('aria-selected', 'true')
    expect(calls.some((call) => call.url.startsWith('/api/admin/invoices'))).toBe(false)
  })

  it('owner’s "Billing" tab: plan, status, debt with its overdue part, the cook’s invoices; paying refreshes the card', async () => {
    let paid = false
    const overdue = invoice({ id: 40, periodStart: '2026-10-01', periodEnd: '2026-11-01', amount: 151_000, overdue: true })
    const pending = invoice()
    const { calls } = mockApi([
      {
        path: '/api/admin/invoices',
        respond: (call) => {
          expect(call.url).toBe('/api/admin/invoices?cookId=5')
          return json({ items: paid ? [pending, { ...overdue, status: 'paid', overdue: false, paidAt: '2026-12-05T10:00:00Z', method: 'cash' }] : [overdue, pending], total: 2, page: 1, pageSize: 50 })
        },
      },
      {
        method: 'POST',
        path: '/api/admin/invoices/40/mark-paid',
        respond: () => {
          paid = true
          return json({ id: 40, cookId: 5, amount: 151_000, status: 'paid', paidAt: '2026-12-05T10:00:00Z', method: 'card', cookStatus: 'active' })
        },
      },
      ...cookRoutes(cookDetail({ status: 'past_due', platformDebt: 304_000 })),
    ])
    renderApp('/cooks/5?tab=billing', 'owner')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.billing') })
    expect(await within(panel).findByText(normalized(formatMoney(304_000)))).toBeInTheDocument()
    expect(await within(panel).findByText(normalized(formatMoney(151_000)), { selector: 'dd, dd *' })).toBeInTheDocument()
    expect(within(panel).getByText(t('status.past_due'))).toBeInTheDocument()
    const table = within(panel).getByRole('table', { name: t('invoices.table') })
    expect(within(table).queryByRole('columnheader', { name: t('invoices.col.cook') })).not.toBeInTheDocument()

    const detailCalls = () => calls.filter((call) => call.url === '/api/admin/cooks/5').length
    const before = detailCalls()
    fireEvent.click(within(table).getAllByRole('button', { name: t('invoice.markPaid') })[0]!)
    const dialog = await screen.findByRole('form', { name: t('invoice.paid.title') })
    fireEvent.click(within(dialog).getByRole('button', { name: t('invoice.paid.submit') }))

    await waitFor(() => expect(detailCalls()).toBeGreaterThan(before))
    await waitFor(() => expect(within(table).getAllByRole('button', { name: t('invoice.markPaid') })).toHaveLength(1))
  })
})

describe('CookPage tabs', () => {
  const tabKeys = ['umumiy', 'faollik', 'bot', 'sayt', 'manzillar', 'billing', 'xatolar', 'audit'] as const

  it('cook page has eight tabs for owner, seven for support', async () => {
    mockApi(cookRoutes())
    const owner = renderApp('/cooks/5', 'owner')
    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
    expect(screen.getAllByRole('tab')).toHaveLength(8)
    for (const key of tabKeys) expect(screen.getByRole('tab', { name: t(`cook.tab.${key}`) })).toBeInTheDocument()
    owner.unmount()

    mockApi(cookRoutes())
    renderApp('/cooks/5', 'support')
    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
    expect(screen.getAllByRole('tab')).toHaveLength(7)
    expect(screen.queryByRole('tab', { name: t('cook.tab.billing') })).not.toBeInTheDocument()
  })
})
