import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { createQueryClient } from '../api/queryClient.ts'
import { t } from '../i18n/index.ts'
import { cookDetail, invoice, plans } from '../test/fixtures.ts'
import { json, mockApi, renderApp } from '../test/renderApp.tsx'

const order = {
  id: 1,
  menuDate: '2026-12-16',
  cookId: 5,
  cookName: 'Dilnoza opa',
  addressKind: 'shared',
  addressName: 'IT Park',
  customerName: 'Aziz',
  total: 30000,
  status: 'accepted',
  paidStatus: 'unpaid',
  paymentMethod: 'cash',
}

const auditRow = {
  id: 1,
  createdAt: '2026-12-04T03:00:00Z',
  actorType: 'system',
  actorName: null,
  courierName: null,
  cookId: null,
  cookName: null,
  impersonating: false,
  action: 'cook.status_auto',
  entity: null,
  entityId: null,
  reason: null,
  before: null,
  after: null,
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

/** A list of 51 rows, 50 to a page, whose only row of page 2 the test can take away. */
function serve(api: string, row: unknown) {
  const server = { total: 51, isSlow: false, release: () => undefined as void }
  const { calls } = mockApi([
    {
      path: api,
      respond: async ({ url }) => {
        const page = Number(new URL(url, 'http://x').searchParams.get('page') ?? 1)
        if (server.isSlow && page === 1) await new Promise<void>((resolve) => (server.release = resolve))
        const items = page === 1 ? [row, row] : server.total > 50 && page === 2 ? [row] : []
        return json({ items, total: server.total, sum: 0, page, pageSize: 50 })
      },
    },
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
  ])
  const asked = () => calls.filter((call) => call.url.startsWith(api)).map((call) => call.url)
  return { server, asked }
}

describe('a list whose last page has lost its last row', () => {
  it.each([
    {
      list: 'orders',
      api: '/api/admin/orders',
      row: order,
      path: '/orders?from=2026-12-01&to=2026-12-23&page=2',
      left: '?from=2026-12-01&to=2026-12-23',
      table: t('orders.table'),
      empty: t('orders.empty'),
    },
    { list: 'audit', api: '/api/admin/audit', row: auditRow, path: '/audit?page=2', left: '', table: t('audit.table'), empty: t('audit.empty') },
    {
      list: 'bot errors',
      api: '/api/admin/bot-errors',
      row: botError,
      path: '/monitoring?errorCode=403&errorPage=2',
      left: '?errorCode=403',
      table: t('monitoring.errors.table'),
      empty: t('errors.empty'),
    },
    {
      list: 'invoices',
      api: '/api/admin/invoices',
      row: invoice({ overdue: true }),
      path: '/billing?status=overdue&page=2',
      left: '?status=overdue',
      table: t('invoices.table'),
      empty: t('invoices.empty'),
    },
  ])('$list: goes to the last page that has rows instead of saying that there is nothing', async ({ api, row, path, left, table, empty }) => {
    const { server, asked } = serve(api, row)
    const client = createQueryClient({ retries: 0 })
    renderApp(path, 'owner', client)
    await screen.findByRole('table', { name: table })

    server.total = 50
    server.isSlow = true
    act(() => void client.invalidateQueries())

    await waitFor(() => expect(window.location.search).toBe(left))
    await waitFor(() => expect(asked().at(-1)).not.toContain('page=2'))
    // On the way there it is loading, not empty.
    expect(screen.queryByText(empty)).not.toBeInTheDocument()
    await act(async () => server.release())
    expect(await screen.findByRole('table', { name: table })).toBeInTheDocument()
    expect(screen.queryByText(empty)).not.toBeInTheDocument()
  })

  it('the cook card: its list turns back too, without a word in the card’s address', async () => {
    const { server, asked } = serve('/api/admin/bot-errors', botError)
    const client = createQueryClient({ retries: 0 })
    renderApp('/cooks/5?tab=xatolar', 'support', client)
    await screen.findByRole('table', { name: t('errors.table') })
    fireEvent.click(screen.getByText('2', { selector: 'button *, button' }))
    await waitFor(() => expect(asked().at(-1)).toBe('/api/admin/bot-errors?cookId=5&page=2'))

    server.total = 50
    act(() => void client.invalidateQueries())

    await waitFor(() => expect(screen.queryByText('2', { selector: 'button *, button' })).not.toBeInTheDocument())
    expect(await screen.findByRole('table', { name: t('errors.table') })).toBeInTheDocument()
    expect(asked().at(-1)).toBe('/api/admin/bot-errors?cookId=5')
    expect(window.location.search).toBe('?tab=xatolar')
  })

  it('a page far past the end, from an old link, opens the last one', async () => {
    const { asked } = serve('/api/admin/audit', auditRow)
    renderApp('/audit?page=9', 'support')

    await waitFor(() => expect(window.location.search).toBe('?page=2'))
    expect(await screen.findByRole('table', { name: t('audit.table') })).toBeInTheDocument()
    expect(asked()).toEqual(['/api/admin/audit?page=9', '/api/admin/audit?page=2'])
  })
})
