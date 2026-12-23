import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { MAX_MONTHLY_PRICE } from '../../api/types.ts'
import { formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { billingReport, dashboard, invoice, invoices, plans } from '../../test/fixtures.ts'
import { json, mockApi, normalized, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

const routes: ApiRoute[] = [
  { path: '/api/admin/dashboard', respond: () => json(dashboard) },
  { path: '/api/admin/invoices', respond: () => json(invoices) },
  { path: '/api/admin/plans', respond: () => json(plans) },
  { path: '/api/admin/billing/report', respond: () => json(billingReport) },
  {
    path: '/api/admin/billing/settings',
    respond: () => json({ cardNumber: '8600 0000 0000 0000', cardHolder: 'Preppa' }),
  },
]

function escape(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
}

function actionsOf(cook: string, period: string) {
  return screen.getByRole('group', { name: t('invoice.actionsFor', { cook, period }) })
}

describe('Billing page', () => {
  it('owner sees "Billing" in the menu and the invoices with the overdue mark and breakdown', async () => {
    const { calls } = mockApi(routes)
    renderApp('/', 'owner')

    fireEvent.click(await screen.findByRole('link', { name: t('nav.billing') }))

    const table = await screen.findByRole('table', { name: t('invoices.table') })
    expect(within(table).getByText(t('invoiceStatus.overdue'))).toBeInTheDocument()
    expect(within(table).getByText(t('invoiceStatus.pending'))).toBeInTheDocument()
    expect(within(table).getByText(t('invoiceStatus.paid'))).toBeInTheDocument()
    expect(within(table).getAllByText(normalized('150 000 + 3 × 1 000')).length).toBeGreaterThan(0)
    expect(within(table).getAllByText(normalized(formatMoney(153_000))).length).toBeGreaterThan(0)
    // Paid rows have no actions.
    expect(within(table).getAllByRole('button', { name: t('invoice.markPaid') })).toHaveLength(2)
    expect(calls.some((call) => call.url === '/api/admin/invoices')).toBe(true)
  })

  it('support has no "Billing" item and gets the 403 screen at /billing', async () => {
    const { calls } = mockApi(routes)
    renderApp('/billing', 'support')

    expect(await screen.findByRole('heading', { name: t('billing.forbidden') })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t('nav.billing') })).not.toBeInTheDocument()
    expect(calls.some((call) => call.url.startsWith('/api/admin/invoices'))).toBe(false)
  })

  it('filters by status and period through the URL', async () => {
    const { calls } = mockApi(routes)
    renderApp('/billing?status=overdue&period=2026-10', 'owner')

    await screen.findByRole('table', { name: t('invoices.table') })
    expect(calls.some((call) => call.url === '/api/admin/invoices?status=overdue&period=2026-10')).toBe(true)
  })

  it('shows the empty state', async () => {
    mockApi([{ path: '/api/admin/invoices', respond: () => json({ items: [], total: 0, page: 1, pageSize: 50 }) }, ...routes])
    renderApp('/billing', 'owner')

    expect(await screen.findByRole('heading', { name: t('invoices.empty') })).toBeInTheDocument()
  })

  it('marks an invoice paid with the chosen method', async () => {
    const { calls } = mockApi([
      {
        method: 'POST',
        path: '/api/admin/invoices/41/mark-paid',
        respond: () => json({ id: 41, cookId: 5, amount: 153_000, status: 'paid', paidAt: '2026-12-05T10:00:00Z', method: 'cash', cookStatus: 'active' }),
      },
      ...routes,
    ])
    renderApp('/billing', 'owner')
    await screen.findByRole('table', { name: t('invoices.table') })

    fireEvent.click(within(actionsOf('Dilnoza opa', 'noyabr 2026')).getByRole('button', { name: t('invoice.markPaid') }))
    const dialog = await screen.findByRole('form', { name: t('invoice.paid.title') })
    fireEvent.click(within(dialog).getByRole('radio', { name: t('method.cash') }))
    fireEvent.click(within(dialog).getByRole('button', { name: t('invoice.paid.submit') }))

    await waitFor(() =>
      expect(calls.find((call) => call.url === '/api/admin/invoices/41/mark-paid')?.body).toEqual({ method: 'cash' }),
    )
    await waitFor(() => expect(screen.queryByRole('form', { name: t('invoice.paid.title') })).not.toBeInTheDocument())
    // The list refetches after the change.
    await waitFor(() => expect(calls.filter((call) => call.url === '/api/admin/invoices').length).toBeGreaterThan(1))
  })

  it('a second click on an already paid invoice shows the 409 text', async () => {
    mockApi([{ method: 'POST', path: '/api/admin/invoices/41/mark-paid', respond: () => problem(409) }, ...routes])
    renderApp('/billing', 'owner')
    await screen.findByRole('table', { name: t('invoices.table') })

    fireEvent.click(within(actionsOf('Dilnoza opa', 'noyabr 2026')).getByRole('button', { name: t('invoice.markPaid') }))
    const dialog = await screen.findByRole('form', { name: t('invoice.paid.title') })
    fireEvent.click(within(dialog).getByRole('button', { name: t('invoice.paid.submit') }))

    expect(await within(dialog).findByText(t('invoice.error.conflict'))).toBeInTheDocument()
  })

  it.each([
    { action: 'mark-paid', open: t('invoice.markPaid'), title: t('invoice.paid.title'), submit: t('invoice.paid.submit') },
    { action: 'cancel', open: t('invoice.cancel'), title: t('invoice.cancel.title'), submit: t('invoice.cancel.submit') },
  ])('a refused $action stays explained when the invoice has left the list', async ({ action, open, title, submit }) => {
    // Paid through an app a moment ago: the refusal reads the overdue list again, and it has nothing left.
    let isPaid = false
    mockApi([
      {
        method: 'POST',
        path: `/api/admin/invoices/40/${action}`,
        respond: () => {
          isPaid = true
          return problem(409)
        },
      },
      {
        path: '/api/admin/invoices',
        respond: () => json({ items: isPaid ? [] : [invoices.items[0]], total: isPaid ? 0 : 1, page: 1, pageSize: 50 }),
      },
      ...routes,
    ])
    renderApp('/billing?status=overdue', 'owner')
    await screen.findByRole('table', { name: t('invoices.table') })
    fireEvent.click(within(actionsOf('Malika', 'oktabr 2026')).getByRole('button', { name: open }))
    const dialog = within(await screen.findByRole('form', { name: title }))
    const reason = dialog.queryByRole('textbox', { name: new RegExp(t('invoice.cancel.reason')) })
    if (reason) fireEvent.change(reason, { target: { value: 'Xato tarif' } })
    fireEvent.click(dialog.getByRole('button', { name: submit }))

    expect(await screen.findByRole('heading', { name: t('invoices.empty') })).toBeInTheDocument()
    expect(within(screen.getByRole('form', { name: title })).getByText(t('invoice.error.conflict'))).toBeInTheDocument()
  })

  it('cancels with a required reason', async () => {
    const { calls } = mockApi([
      {
        method: 'POST',
        path: '/api/admin/invoices/41/cancel',
        respond: () => json({ id: 41, cookId: 5, amount: 153_000, status: 'cancelled', paidAt: null, method: null, cookStatus: 'active' }),
      },
      ...routes,
    ])
    renderApp('/billing', 'owner')
    await screen.findByRole('table', { name: t('invoices.table') })

    fireEvent.click(within(actionsOf('Dilnoza opa', 'noyabr 2026')).getByRole('button', { name: t('invoice.cancel') }))
    const dialog = await screen.findByRole('form', { name: t('invoice.cancel.title') })
    const submit = within(dialog).getByRole('button', { name: t('invoice.cancel.submit') })
    fireEvent.click(submit)
    expect(calls.some((call) => call.url === '/api/admin/invoices/41/cancel')).toBe(false)
    fireEvent.change(within(dialog).getByRole('textbox', { name: new RegExp(t('invoice.cancel.reason')) }), {
      target: { value: ' Xato tarif ' },
    })
    fireEvent.click(submit)

    await waitFor(() =>
      expect(calls.find((call) => call.url === '/api/admin/invoices/41/cancel')?.body).toEqual({ reason: 'Xato tarif' }),
    )
  })

  it('reminds, and a second reminder the same day shows the 409 text', async () => {
    let sent = 0
    mockApi([
      {
        method: 'POST',
        path: '/api/admin/invoices/41/remind',
        respond: () => (sent++ === 0 ? json({ ...invoice(), cookStatus: 'active' }) : problem(409)),
      },
      ...routes,
    ])
    renderApp('/billing', 'owner')
    await screen.findByRole('table', { name: t('invoices.table') })
    const remind = within(actionsOf('Dilnoza opa', 'noyabr 2026')).getByRole('button', { name: t('invoice.remind') })

    fireEvent.click(remind)
    expect(await screen.findByText(t('invoice.remind.done'))).toBeInTheDocument()
    await waitFor(() => expect(remind).not.toBeDisabled())
    fireEvent.click(remind)
    expect(await screen.findByText(t('invoice.error.remindConflict'))).toBeInTheDocument()
  })

  it('creates a plan and shows the server’s field error', async () => {
    let attempt = 0
    const { calls } = mockApi([
      {
        method: 'POST',
        path: '/api/admin/plans',
        respond: () =>
          attempt++ === 0
            ? problem(400, { name: ['A plan with this name exists.'] })
            : json({ id: 3, name: 'Biznes', monthlyPrice: 250_000, perOrderPrice: 0, trialDays: 14, active: true, cooks: 0 }, 201),
      },
      ...routes,
    ])
    renderApp('/billing?tab=tariflar', 'owner')

    const table = await screen.findByRole('table', { name: t('plans.table') })
    expect(within(table).getByText('Start')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: t('plans.new') }))
    const dialog = await screen.findByRole('form', { name: t('plan.dialog.create') })
    fireEvent.change(within(dialog).getByRole('textbox', { name: new RegExp(t('plan.field.name')) }), {
      target: { value: 'Biznes' },
    })
    // An empty price is refused here, never saved as 0; "99.000" is ninety-nine thousand.
    fireEvent.click(within(dialog).getByRole('button', { name: t('plan.save') }))
    expect(within(dialog).getByText(normalized(t('plan.priceRange', { max: formatMoney(MAX_MONTHLY_PRICE) })))).toBeInTheDocument()
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
    fireEvent.change(within(dialog).getByRole('textbox', { name: new RegExp(t('plan.field.monthly')) }), {
      target: { value: '99.000' },
    })
    expect(within(dialog).getByText(normalized(formatMoney(99_000)))).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: t('plan.save') }))
    expect(await within(dialog).findByText(t('common.serverRejected', { detail: 'A plan with this name exists.' }))).toBeInTheDocument()

    fireEvent.click(within(dialog).getByRole('button', { name: t('plan.save') }))
    await waitFor(() => expect(screen.queryByRole('form', { name: t('plan.dialog.create') })).not.toBeInTheDocument())
    expect(calls.filter((call) => call.method === 'POST')[1]?.body).toEqual({
      name: 'Biznes',
      monthlyPrice: 99_000,
      perOrderPrice: 0,
      trialDays: 14,
    })
  })

  it('edits a plan and says whether it stays on', async () => {
    const { calls } = mockApi([
      { method: 'PUT', path: '/api/admin/plans/2', respond: () => json({ ...plans[1]!, active: false }) },
      ...routes,
    ])
    renderApp('/billing?tab=tariflar', 'owner')

    await screen.findByRole('table', { name: t('plans.table') })
    fireEvent.click(screen.getAllByRole('button', { name: t('plans.edit') })[1]!)
    const dialog = await screen.findByRole('form', { name: t('plan.dialog.edit') })
    fireEvent.click(within(dialog).getByRole('switch', { name: t('plan.field.active') }))
    fireEvent.click(within(dialog).getByRole('button', { name: t('plan.save') }))

    await waitFor(() =>
      expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
        name: 'Pro',
        monthlyPrice: 199_000,
        perOrderPrice: 500,
        trialDays: 14,
        active: false,
      }),
    )
  })

  it('shows the receipts report: received, expected, arrears and debtors', async () => {
    mockApi(routes)
    renderApp('/billing?tab=tushum', 'owner')

    const debtors = await screen.findByRole('table', { name: t('report.debtors') })
    expect(within(debtors).getByRole('link', { name: 'Malika' })).toHaveAttribute('href', '/cooks/6?tab=billing')
    expect(screen.getByText(t('report.arrearsHint', { count: 1 }))).toBeInTheDocument()
    const months = screen.getByRole('table', { name: t('report.months') })
    expect(within(months).getByText('noyabr 2026')).toBeInTheDocument()
    expect(within(months).getByText(normalized(formatMoney(304_000)))).toBeInTheDocument()
  })

  it('saves the payment details', async () => {
    const { calls } = mockApi([
      {
        method: 'PUT',
        path: '/api/admin/billing/settings',
        respond: () => json({ cardNumber: '8600 0000 0000 0000', cardHolder: 'Preppa MChJ' }),
      },
      ...routes,
    ])
    renderApp('/billing?tab=rekvizitlar', 'owner')

    const form = await screen.findByRole('form', { name: t('settings.title') })
    expect(within(form).getByRole('textbox', { name: new RegExp(escape(t('settings.cardNumber'))) })).toHaveValue('8600 0000 0000 0000')
    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('settings.cardHolder')) }), {
      target: { value: 'Preppa MChJ' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('settings.save') }))

    await waitFor(() =>
      expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
        cardNumber: '8600 0000 0000 0000',
        cardHolder: 'Preppa MChJ',
      }),
    )
  })
})
