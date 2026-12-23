import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { t } from '../i18n/index.ts'
import { setLanguage } from '../i18n/language.ts'
import { cookDetail, invoices, plans } from '../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiCall, type ApiRoute } from '../test/renderApp.tsx'

const order = {
  id: 1,
  menuDate: '2026-12-16',
  cookId: 5,
  cookName: 'Dilnoza opa',
  addressKind: 'pickup',
  addressName: null,
  customerName: 'Aziz',
  total: 30000,
  status: 'accepted',
  paidStatus: 'unpaid',
  paymentMethod: 'cash',
}

const botError = {
  createdAt: '2026-12-04T05:00:00Z',
  cookId: 5,
  cookName: 'Dilnoza opa',
  botId: 11,
  chatId: 77,
  method: 'sendMessage',
  errorCode: 403,
  description: 'Forbidden: bot was blocked',
}

const auditEntry = {
  id: 1,
  createdAt: '2026-12-04T05:00:00Z',
  actorType: 'owner',
  actorName: 'Sardor',
  courierName: null,
  cookId: 5,
  cookName: 'Dilnoza opa',
  impersonating: false,
  action: 'cook.block',
  entity: 'cooks',
  entityId: '5',
  reason: 'Shikoyat',
  before: null,
  after: null,
}

const routes: ApiRoute[] = [
  { path: '/api/admin/orders', respond: () => json({ items: [order], total: 1, sum: 30000 }) },
  { path: '/api/admin/audit', respond: () => json({ items: [], total: 0 }) },
  { path: '/api/admin/bot-errors', respond: () => json({ items: [botError], total: 101 }) },
  {
    path: '/api/admin/monitoring',
    respond: () =>
      json({
        webhooks: [],
        outbox: { pending: 0, oldestPendingAt: null, failedLastDay: 0 },
        jobs: { available: true, items: [] },
      }),
  },
  { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
  { path: '/api/admin/plans', respond: () => json(plans) },
]

/** The last request for the bot errors, without its path. */
const lastBotErrors = (calls: ApiCall[]) =>
  calls.filter((call) => call.url.startsWith('/api/admin/bot-errors')).at(-1)?.url.replace('/api/admin/bot-errors', '')

/** Keys as they come on a slow phone: the next one before the page has been drawn again. */
function typeFast(field: HTMLInputElement, keys: string) {
  // Without it React draws everything between two events, as it does for `fireEvent`.
  vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', false)
  const setValue = Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')!.set!
  for (const key of keys) {
    setValue.call(field, field.value + key)
    field.dispatchEvent(new Event('input', { bubbles: true }))
  }
}

describe('list filters in the URL', () => {
  it('reads the orders filters from a copied link and ignores unknown values', async () => {
    const { calls } = mockApi(routes)

    renderApp('/orders?from=2026-12-01&to=2026-12-10&status=delivered&paid=wat&addressKind=pickup&cookId=x', 'owner')

    await screen.findByRole('table', { name: t('orders.table') })
    expect(calls.find((call) => call.url.startsWith('/api/admin/orders'))?.url).toBe(
      '/api/admin/orders?from=2026-12-01&to=2026-12-10&status=delivered&addressKind=pickup',
    )
  })

  it('writes a changed filter to the URL, and back returns to the previous one', async () => {
    mockApi(routes)
    renderApp('/audit?from=2026-12-01', 'owner')

    fireEvent.click(await screen.findByRole('combobox', { name: t('audit.filter.action') }))
    fireEvent.click(await screen.findByRole('option', { name: t('audit.action.cook.block') }))
    await waitFor(() => expect(window.location.search).toBe('?from=2026-12-01&action=cook.block'))

    act(() => window.history.back())
    await waitFor(() => expect(window.location.search).toBe('?from=2026-12-01'))
  })

  it('keeps every digit of a cook id typed faster than the orders are drawn, and asks once', async () => {
    const { calls } = mockApi(routes)
    renderApp('/orders?from=2026-12-01&to=2026-12-10', 'owner')
    const cook = await screen.findByRole<HTMLInputElement>('textbox', { name: t('orders.filter.cook') })

    typeFast(cook, '12345')

    expect(cook).toHaveValue('12345')
    await waitFor(() => expect(window.location.search).toBe('?from=2026-12-01&to=2026-12-10&cookId=12345'))
    expect(cook).toHaveValue('12345')
    await waitFor(() => expect(calls.at(-1)?.url).toContain('cookId=12345'))
    expect(calls.filter((call) => call.url.includes('cookId='))).toHaveLength(1)
  })

  it('does not call the admin back from the next page for a filter typed just before leaving', async () => {
    mockApi(routes)
    renderApp('/orders', 'owner')
    fireEvent.change(await screen.findByRole('textbox', { name: t('orders.filter.cook') }), { target: { value: '5' } })

    // The next page still loads: the address is its own already, the orders are on screen until it is there.
    window.history.pushState({}, '', '/audit?action=cook.block')
    await new Promise((resolve) => setTimeout(resolve, 500))

    expect(window.location.pathname + window.location.search).toBe('/audit?action=cook.block')
  })

  async function pick(filter: string, option: string) {
    fireEvent.click(await screen.findByRole('combobox', { name: filter }))
    fireEvent.click(await screen.findByRole('option', { name: option }))
  }

  it.each([
    ['orders', '/orders?from=2026-12-01&to=2026-12-10&page=2', () => pick(t('orders.filter.status'), t('orderStatus.delivered')), '?from=2026-12-01&to=2026-12-10&status=delivered'],
    ['audit', '/audit?page=2', () => pick(t('audit.filter.action'), t('audit.action.cook.block')), '?action=cook.block'],
    ['invoices', '/billing?page=2', () => pick(t('invoices.filter.status'), t('invoices.filter.overdue')), '?status=overdue'],
    [
      'bot errors',
      '/monitoring?errorPage=2',
      async () => fireEvent.change(await screen.findByRole('textbox', { name: t('errors.filter.code') }), { target: { value: '403' } }),
      '?errorCode=403',
    ],
  ])('a new filter of the %s starts from the first page', async (_, path, filter, search) => {
    // Every list has a second page, with the filter too: nothing else takes the admin back to the first.
    mockApi([
      { path: '/api/admin/orders', respond: () => json({ items: [order], total: 101, sum: 30000 }) },
      { path: '/api/admin/audit', respond: () => json({ items: [auditEntry], total: 101 }) },
      { path: '/api/admin/invoices', respond: () => json({ ...invoices, total: 101 }) },
      ...routes,
    ])
    renderApp(path, 'owner')

    await filter()

    await waitFor(() => expect(window.location.search).toBe(search))
  })

  it('reads the filters and the page of the bot errors from a copied link', async () => {
    const { calls } = mockApi(routes)
    renderApp('/monitoring?errorCode=403&errorFrom=2026-12-01&errorTo=2026-12-10&errorPage=2', 'support')

    await screen.findByRole('table', { name: t('monitoring.errors.table') })
    expect(lastBotErrors(calls)).toBe('?errorCode=403&from=2026-12-01&to=2026-12-10&page=2')
    expect(screen.getByRole('textbox', { name: t('errors.filter.code') })).toHaveValue('403')
  })

  it('keeps the filters and the page of the bot errors when the admin comes back to Monitoring', async () => {
    const { calls } = mockApi(routes)
    renderApp('/monitoring', 'support')
    const code = await screen.findByRole('textbox', { name: t('errors.filter.code') })

    // Two digits are not a code yet: they stay in the field, and nothing is asked.
    fireEvent.change(code, { target: { value: '40' } })
    expect(code).toHaveValue('40')
    expect(window.location.search).toBe('')
    fireEvent.change(code, { target: { value: '403' } })
    await waitFor(() => expect(window.location.search).toBe('?errorCode=403'))
    const from = screen.getByRole('combobox', { name: t('errors.filter.from') })
    fireEvent.change(from, { target: { value: '2026-12-01' } })
    fireEvent.keyDown(from, { key: 'Enter' })
    await waitFor(() => expect(window.location.search).toBe('?errorCode=403&errorFrom=2026-12-01'))
    fireEvent.click(await screen.findByText('2', { selector: 'button *, button' }))
    await waitFor(() => expect(lastBotErrors(calls)).toBe('?errorCode=403&from=2026-12-01&page=2'))
    expect(window.location.search).toBe('?errorCode=403&errorFrom=2026-12-01&errorPage=2')

    fireEvent.click(screen.getByRole('link', { name: t('audit.title') }))
    await screen.findByRole('heading', { name: t('audit.title') })
    act(() => window.history.back())

    expect(await screen.findByRole('textbox', { name: t('errors.filter.code') })).toHaveValue('403')
    await waitFor(() => expect(lastBotErrors(calls)).toBe('?errorCode=403&from=2026-12-01&page=2'))
    // Clearing the field asks for every error again, from the first page.
    fireEvent.change(screen.getByRole('textbox', { name: t('errors.filter.code') }), { target: { value: '40' } })
    await waitFor(() => expect(window.location.search).toBe('?errorFrom=2026-12-01'))
    expect(screen.getByRole('textbox', { name: t('errors.filter.code') })).toHaveValue('40')
  })

  it('leaves the address of the cook card alone when its list of errors turns a page', async () => {
    const { calls } = mockApi(routes)
    renderApp('/cooks/5?tab=xatolar', 'support')
    await screen.findByRole('table', { name: t('errors.table') })

    fireEvent.click(screen.getByText('2', { selector: 'button *, button' }))

    await waitFor(() => expect(lastBotErrors(calls)).toBe('?cookId=5&page=2'))
    expect(window.location.search).toBe('?tab=xatolar')
  })

  it('shows a pickup order as such, and new column headers after a language switch', async () => {
    mockApi(routes)
    renderApp('/orders', 'owner')

    expect(await screen.findByRole('cell', { name: t('orders.kind.pickup') })).toBeInTheDocument()
    expect(document.title).toBe(`${t('orders.title')} · ${t('app.title')}`)

    act(() => setLanguage('ru'))

    expect(await screen.findByRole('columnheader', { name: t('orders.col.date') })).toBeInTheDocument()
    expect(t('orders.col.date')).not.toBe('Menyu sanasi')
  })
})
