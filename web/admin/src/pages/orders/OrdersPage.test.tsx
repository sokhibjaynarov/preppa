import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import { json, mockApi, normalized, renderApp } from '../../test/renderApp.tsx'

const orders = {
  items: [
    {
      id: 12,
      menuDate: '2026-12-04',
      cookId: 5,
      cookName: 'Dilnoza',
      addressKind: 'shared',
      addressName: 'IT Park',
      customerName: 'Sardor',
      total: 45000,
      status: 'on_the_way',
      paidStatus: 'unpaid',
      paymentMethod: 'cash',
    },
    {
      id: 11,
      menuDate: '2026-12-04',
      cookId: 5,
      cookName: 'Dilnoza',
      addressKind: 'personal',
      addressName: null,
      customerName: 'Malika',
      total: 30000,
      status: 'delivered',
      paidStatus: 'paid',
      paymentMethod: 'credit',
    },
  ],
  total: 2,
  sum: 75000,
}

describe('Orders page', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('renders rows with status labels, the count and the sum; support may open it', async () => {
    const { calls } = mockApi([{ path: '/api/admin/orders', respond: () => json(orders) }])
    renderApp('/orders', 'support')

    const table = await screen.findByRole('table', { name: t('orders.table') })
    expect(within(table).getByText(t('orderStatus.on_the_way'))).toBeInTheDocument()
    expect(within(table).getByText(t('orderStatus.delivered'))).toBeInTheDocument()
    expect(within(table).getByText('IT Park')).toBeInTheDocument()
    expect(within(table).getByText('Sardor')).toBeInTheDocument()
    expect(screen.getByText(t('orders.count', { count: 2 }))).toBeInTheDocument()
    expect(screen.getByText(normalized(t('orders.sum', { amount: '75 000 so‘m' })))).toBeInTheDocument()
    expect(calls[0].url).toMatch(/^\/api\/admin\/orders\?from=\d{4}-\d{2}-\d{2}&to=\d{4}-\d{2}-\d{2}$/)
  })

  it('shows a personal address only as "Shaxsiy"', async () => {
    mockApi([{ path: '/api/admin/orders', respond: () => json(orders) }])
    renderApp('/orders', 'owner')

    const table = await screen.findByRole('table', { name: t('orders.table') })
    const row = within(table).getByText('Malika').closest('tr')!
    expect(within(row).getByText(t('orders.personal'))).toBeInTheDocument()
    expect(within(row).queryByText('IT Park')).not.toBeInTheDocument()
  })

  it('refetches with the new params when a filter changes', async () => {
    const { calls } = mockApi([{ path: '/api/admin/orders', respond: () => json(orders) }])
    renderApp('/orders', 'owner')
    const cook = await screen.findByRole('textbox', { name: t('orders.filter.cook') })

    fireEvent.change(cook, { target: { value: '5' } })

    await waitFor(() => expect(calls.some((call) => call.url.includes('cookId=5'))).toBe(true))
  })

  it('shows an empty state', async () => {
    mockApi([{ path: '/api/admin/orders', respond: () => json({ items: [], total: 0, sum: 0 }) }])
    renderApp('/orders', 'owner')
    expect(await screen.findByText(t('orders.empty'))).toBeInTheDocument()
  })
})
