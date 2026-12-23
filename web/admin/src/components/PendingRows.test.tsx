import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { t } from '../i18n/index.ts'
import { cookStatusLabel } from '../i18n/labels.ts'
import { cookItem } from '../test/fixtures.ts'
import { json, mockApi, normalized, renderApp } from '../test/renderApp.tsx'

const order = (id: number, status: string, total: number) => ({
  id,
  menuDate: '2026-12-16',
  cookId: 5,
  cookName: 'Dilnoza opa',
  addressKind: 'shared',
  addressName: 'IT Park',
  customerName: 'Aziz',
  total,
  status,
  paidStatus: 'unpaid',
  paymentMethod: 'cash',
})

/** Answers a request whose URL has `slow` in it only when the test says so. */
function held(path: string, slow: string, now: unknown, later: unknown) {
  let release = () => undefined as void
  mockApi([
    {
      path,
      respond: async ({ url }) => {
        if (!url.includes(slow)) return json(now)
        await new Promise<void>((resolve) => (release = resolve))
        return json(later)
      },
    },
    { path: '/api/admin/plans', respond: () => json([]) },
  ])
  return { answer: () => act(async () => release()) }
}

/** The part of the page that says that it is being read again. */
const busy = () => document.querySelector<HTMLElement>('[aria-busy="true"]')

describe('the rows of the previous choice while the new ones are on their way', () => {
  it('orders: a new filter marks the old rows and their sum as loading until its own come', async () => {
    const { answer } = held(
      '/api/admin/orders',
      'status=cancelled',
      { items: [order(1, 'delivered', 1_200_000)], total: 1, sum: 1_200_000 },
      { items: [order(2, 'cancelled', 50_000)], total: 1, sum: 0 },
    )
    renderApp('/orders', 'owner')
    await screen.findByRole('table', { name: t('orders.table') })
    expect(busy()).toBeNull()

    fireEvent.click(screen.getByRole('combobox', { name: new RegExp(t('orders.filter.status')) }))
    fireEvent.click(await screen.findByRole('option', { name: t('orderStatus.cancelled') }))

    await waitFor(() => expect(busy()).not.toBeNull())
    expect(within(busy()!).getByText(normalized(t('orders.sum', { amount: '1 200 000 so‘m' })))).toBeInTheDocument()
    expect(within(busy()!).getByRole('progressbar', { name: t('common.loading') })).toBeInTheDocument()

    await answer()

    await waitFor(() => expect(busy()).toBeNull())
    expect(within(screen.getByRole('table', { name: t('orders.table') })).getByText(t('orderStatus.cancelled'))).toBeInTheDocument()
    expect(screen.queryByRole('progressbar', { name: t('common.loading') })).not.toBeInTheDocument()
  })

  it('a next page does the same, and the pager keeps the focus', async () => {
    const { answer } = held(
      '/api/admin/orders',
      'page=2',
      { items: [order(1, 'delivered', 45_000)], total: 51, sum: 45_000 },
      { items: [order(2, 'cancelled', 50_000)], total: 51, sum: 45_000 },
    )
    renderApp('/orders', 'owner')
    await screen.findByRole('table', { name: t('orders.table') })
    const next = screen.getByText('2', { selector: 'button *, button' }).closest('button')!
    next.focus()
    fireEvent.click(next)

    await waitFor(() => expect(busy()).not.toBeNull())
    expect(next).toHaveFocus()
    await answer()
    await waitFor(() => expect(busy()).toBeNull())
    expect(next).toHaveFocus()
  })

  it('cooks: a new filter too', async () => {
    const { answer } = held('/api/admin/cooks', 'status=suspended', { items: [cookItem()], sources: [] }, { items: [], sources: [] })
    renderApp('/cooks', 'owner')
    await screen.findByRole('table', { name: t('cooks.table') })

    fireEvent.click(screen.getByRole('combobox', { name: new RegExp(t('cooks.filter.status')) }))
    fireEvent.click(await screen.findByRole('option', { name: cookStatusLabel('suspended') }))

    await waitFor(() => expect(busy()).not.toBeNull())
    await answer()
    expect(await screen.findByText(t('cooks.empty'))).toBeInTheDocument()
    expect(busy()).toBeNull()
  })
})
