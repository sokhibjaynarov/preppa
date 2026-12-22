import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { t } from '../i18n/index.ts'
import { setLanguage } from '../i18n/language.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../test/renderApp.tsx'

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

const routes: ApiRoute[] = [
  { path: '/api/admin/orders', respond: () => json({ items: [order], total: 1, sum: 30000 }) },
  { path: '/api/admin/audit', respond: () => json({ items: [], total: 0 }) },
]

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
