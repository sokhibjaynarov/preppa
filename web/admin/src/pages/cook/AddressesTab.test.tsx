import { screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookAddressesResponse } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, problem, type ApiRoute } from '../../test/renderApp.tsx'

const addresses: CookAddressesResponse = {
  days: 30,
  shared: [
    {
      id: 1,
      name: 'IT Park',
      active: true,
      addressText: 'Amir Temur 1',
      contactName: 'Aziza',
      contactPhone: '+998 90 *** ** 12',
      orders: 12,
      menus: 3,
      bonusReached: 2,
      bonusShare: 0.6667,
    },
    {
      id: 2,
      name: 'Eski bino',
      active: false,
      addressText: null,
      contactName: null,
      contactPhone: null,
      orders: 0,
      menus: 0,
      bonusReached: 0,
      bonusShare: 0,
    },
  ],
  personalCount: 4,
  personalOrders: 9,
}

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
    { path: '/api/admin/cooks/5/addresses', respond: () => json(addresses) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('cook card "Manzillar"', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists shared addresses with orders, menus and a rounded-down bonus share, and the personal summary', async () => {
    mockApi(routes())
    renderApp('/cooks/5?tab=manzillar', 'support')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.manzillar') })
    const table = await within(panel).findByRole('table', { name: t('addresses.table') })
    const row = within(table).getByText('IT Park').closest('tr')!
    expect(within(row).getByText('Amir Temur 1')).toBeInTheDocument()
    expect(within(row).getByText('Aziza')).toBeInTheDocument()
    expect(within(row).getByText('+998 90 *** ** 12')).toBeInTheDocument()
    expect(within(row).getByText('12')).toBeInTheDocument()
    expect(within(row).getByText('66%')).toBeInTheDocument()
    const inactive = within(table).getByText('Eski bino').closest('tr')!
    expect(within(inactive).getByText(t('addresses.inactive'))).toBeInTheDocument()
    expect(within(panel).getByText(t('addresses.note'))).toBeInTheDocument()
    expect(within(panel).getByText(t('addresses.personal', { count: 4, orders: 9 }))).toBeInTheDocument()
  })

  it('shows the empty state when the cook has no shared address', async () => {
    mockApi(routes([{ path: '/api/admin/cooks/5/addresses', respond: () => json({ ...addresses, shared: [] }) }]))
    renderApp('/cooks/5?tab=manzillar', 'support')
    expect(await screen.findByText(t('addresses.empty'))).toBeInTheDocument()
  })

  it('shows an error with retry when loading fails', async () => {
    mockApi(routes([{ path: '/api/admin/cooks/5/addresses', respond: () => problem(500) }]))
    renderApp('/cooks/5?tab=manzillar', 'owner')
    expect(await screen.findByRole('button', { name: t('common.retry') })).toBeInTheDocument()
  })
})
