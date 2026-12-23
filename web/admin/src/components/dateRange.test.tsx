import { fireEvent, screen, waitFor } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { t } from '../i18n/index.ts'
import { json, mockApi, renderApp, type ApiCall } from '../test/renderApp.tsx'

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

function serve() {
  return mockApi([
    { path: '/api/admin/orders', respond: () => json({ items: [order], total: 1, sum: 30000 }) },
    { path: '/api/admin/audit', respond: () => json({ items: [], total: 0 }) },
    { path: '/api/admin/bot-errors', respond: () => json({ items: [], total: 0 }) },
    {
      path: '/api/admin/monitoring',
      respond: () =>
        json({
          webhooks: [],
          outbox: { pending: 0, oldestPendingAt: null, failedLastDay: 0 },
          jobs: { available: true, items: [] },
        }),
    },
  ])
}

const asked = (calls: ApiCall[], path: string) => calls.filter((call) => call.url.startsWith(path)).map((call) => call.url)

/** Types a date as an admin does, and leaves the field with Enter. */
async function typeDate(label: string, value: string) {
  const field = await screen.findByRole('combobox', { name: label })
  fireEvent.change(field, { target: { value } })
  fireEvent.keyDown(field, { key: 'Enter' })
}

const dateTo = (label: string) => screen.findByRole('combobox', { name: label })

describe('a date range that the server refuses', () => {
  it('orders: more than 92 days are explained under the field, and nothing is asked until the range is right', async () => {
    const { calls } = serve()
    renderApp('/orders?from=2026-12-01&to=2026-12-23', 'support')
    await screen.findByRole('table', { name: t('orders.table') })

    await typeDate(t('orders.filter.from'), '2026-09-22')

    await waitFor(async () =>
      expect(await dateTo(t('orders.filter.to'))).toHaveAccessibleDescription(t('common.range.tooLong', { days: 92 })),
    )
    expect(await dateTo(t('orders.filter.to'))).toBeInvalid()
    // The rows of the range before would stand under dates that are not theirs.
    expect(screen.queryByRole('table', { name: t('orders.table') })).not.toBeInTheDocument()
    expect(screen.queryByText(t('common.loadError'))).not.toBeInTheDocument()
    expect(asked(calls, '/api/admin/orders')).toEqual(['/api/admin/orders?from=2026-12-01&to=2026-12-23'])

    // The 92nd day is still allowed.
    await typeDate(t('orders.filter.from'), '2026-09-23')

    expect(await screen.findByRole('table', { name: t('orders.table') })).toBeInTheDocument()
    expect(asked(calls, '/api/admin/orders').at(-1)).toBe('/api/admin/orders?from=2026-09-23&to=2026-12-23')
    expect(await dateTo(t('orders.filter.to'))).toBeValid()
  })

  it.each([
    { page: '/orders?from=2026-12-01&to=2026-12-23', api: '/api/admin/orders', list: 'orders' },
    { page: '/audit?from=2026-12-01&to=2026-12-23', api: '/api/admin/audit', list: 'audit' },
    { page: '/monitoring', api: '/api/admin/bot-errors', list: 'errors' },
  ] as const)('$list: an end before the start is explained under the field, and nothing is asked', async ({ page, api, list }) => {
    const { calls } = serve()
    renderApp(page, 'support')
    await typeDate(t(`${list}.filter.to`), '2026-12-23')
    await waitFor(() => expect(asked(calls, api).at(-1)).toContain('to=2026-12-23'))
    const before = asked(calls, api).length

    await typeDate(t(`${list}.filter.from`), '2026-12-24')

    await waitFor(async () => expect(await dateTo(t(`${list}.filter.to`))).toHaveAccessibleDescription(t('common.range.order')))
    expect(screen.queryByText(t('common.loadError'))).not.toBeInTheDocument()
    expect(asked(calls, api)).toHaveLength(before)
  })

  it('audit: a long range is not refused', async () => {
    const { calls } = serve()
    renderApp('/audit?from=2026-01-01&to=2026-12-23', 'support')

    expect(await screen.findByText(t('audit.empty'))).toBeInTheDocument()
    expect(asked(calls, '/api/admin/audit')).toEqual(['/api/admin/audit?from=2026-01-01&to=2026-12-23'])
  })
})
