import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookListItem } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookItem, plans } from '../../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiCall } from '../../test/renderApp.tsx'

function listCalls(calls: ApiCall[]): string[] {
  return calls.filter((call) => call.url.startsWith('/api/admin/cooks')).map((call) => call.url)
}

function cooksRoutes(items: CookListItem[] = [cookItem()], sources: string[] = ['olx', 'tanish']) {
  return [
    { path: '/api/admin/cooks', respond: () => json({ items, sources }) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

function sortControl(columnName: string): HTMLElement {
  const header = screen.getByRole('columnheader', { name: new RegExp(columnName) })
  return within(header).getByRole('button')
}

describe('CooksPage', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
  })

  it('renders the rows with the name as a link to the card', async () => {
    mockApi(cooksRoutes([cookItem(), cookItem({ id: 6, name: 'Malika', phone: '+998 90 *** ** 77', status: 'past_due', planName: 'Pro', planId: 2 })]))
    renderApp('/cooks')

    const table = await screen.findByRole('table', { name: t('cooks.table') })
    expect(within(table).getByRole('link', { name: 'Dilnoza opa' })).toHaveAttribute('href', '/cooks/5')
    expect(within(table).getByRole('link', { name: 'Malika' })).toHaveAttribute('href', '/cooks/6')
    expect(within(table).getByText('+998901234512')).toBeInTheDocument()
    expect(within(table).getByText(t('status.past_due'))).toBeInTheDocument()
    expect(within(table).getByText(t('cooks.noPlan'))).toBeInTheDocument()
    expect(screen.getByText(t('cooks.count', { count: 2 }))).toBeInTheDocument()
  })

  it('sends the filters from the URL to the server', async () => {
    const { calls } = mockApi(cooksRoutes())
    renderApp('/cooks?status=trial&planId=2&activity=at_risk&source=olx&q=dil&sort=debt&dir=desc')

    await screen.findByRole('table', { name: t('cooks.table') })
    expect(listCalls(calls)).toContain(
      '/api/admin/cooks?status=trial&planId=2&activity=at_risk&source=olx&q=dil&sort=debt&dir=desc',
    )
    expect(screen.getByRole('searchbox', { name: t('cooks.search') })).toHaveValue('dil')
  })

  it('ignores unknown filter values instead of sending them', async () => {
    const { calls } = mockApi(cooksRoutes())
    renderApp('/cooks?status=bogus&sort=nope&planId=x')

    await screen.findByRole('table', { name: t('cooks.table') })
    expect(listCalls(calls)).toEqual(['/api/admin/cooks'])
  })

  it('debounces the search and puts it in the URL', async () => {
    const { calls } = mockApi(cooksRoutes())
    renderApp('/cooks')
    await screen.findByRole('table', { name: t('cooks.table') })

    const search = screen.getByRole('searchbox', { name: t('cooks.search') })
    fireEvent.change(search, { target: { value: 'D' } })
    fireEvent.change(search, { target: { value: 'Dil' } })

    await waitFor(() => expect(listCalls(calls)).toContain('/api/admin/cooks?q=Dil'))
    expect(listCalls(calls)).not.toContain('/api/admin/cooks?q=D')
    expect(window.location.search).toBe('?q=Dil')
  })

  it('sorts on the server from the column headers', async () => {
    const { calls } = mockApi(cooksRoutes())
    renderApp('/cooks')
    await screen.findByRole('table', { name: t('cooks.table') })

    expect(screen.getByRole('columnheader', { name: new RegExp(t('cooks.col.name')) })).toHaveAttribute(
      'aria-sort',
      'ascending',
    )

    fireEvent.click(sortControl(t('cooks.col.orders7Days')))
    await waitFor(() => expect(listCalls(calls)).toContain('/api/admin/cooks?sort=orders_7_days&dir=asc'))
    await waitFor(() =>
      expect(
        screen.getByRole('columnheader', { name: new RegExp(t('cooks.col.orders7Days')) }),
      ).toHaveAttribute('aria-sort', 'ascending'),
    )

    fireEvent.click(sortControl(t('cooks.col.orders7Days')))
    await waitFor(() => expect(listCalls(calls)).toContain('/api/admin/cooks?sort=orders_7_days&dir=desc'))
  })

  it('shows an empty state with a reset when the filters match nothing', async () => {
    const { calls } = mockApi(cooksRoutes([]))
    renderApp('/cooks?status=churned')

    expect(await screen.findByText(t('cooks.emptyFiltered'))).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: t('cooks.clearFilters') }))

    await waitFor(() => expect(listCalls(calls)).toContain('/api/admin/cooks'))
    expect(window.location.search).toBe('')
  })

  it('shows the no-cooks empty state without filters', async () => {
    mockApi(cooksRoutes([]))
    renderApp('/cooks')

    expect(await screen.findByText(t('cooks.emptyAll'))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('cooks.clearFilters') })).not.toBeInTheDocument()
  })

  it('shows an error with a retry when the list fails', async () => {
    let fail = true
    mockApi([
      {
        path: '/api/admin/cooks',
        respond: () => (fail ? problem(500) : json({ items: [cookItem()], sources: [] })),
      },
      { path: '/api/admin/plans', respond: () => json(plans) },
    ])
    renderApp('/cooks')

    expect(await screen.findByText(t('common.loadError'))).toBeInTheDocument()
    fail = false
    fireEvent.click(screen.getByRole('button', { name: t('common.retry') }))

    expect(await screen.findByRole('link', { name: 'Dilnoza opa' })).toBeInTheDocument()
  })

  it('downloads the CSV with the same query and the token', async () => {
    const createObjectURL = vi.fn(() => 'blob:csv')
    const revokeObjectURL = vi.fn()
    vi.stubGlobal('URL', Object.assign(URL, { createObjectURL, revokeObjectURL }))
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {})
    const { fetch, calls } = mockApi([
      ...cooksRoutes(),
      { path: '/api/admin/cooks.csv', respond: () => new Response('id,name\n', { status: 200 }) },
    ])
    renderApp('/cooks?status=trial')
    await screen.findByRole('table', { name: t('cooks.table') })

    fireEvent.click(screen.getByRole('button', { name: t('cooks.export') }))

    await waitFor(() => expect(click).toHaveBeenCalled())
    const csvCall = calls.findIndex((call) => call.url === '/api/admin/cooks.csv?status=trial')
    expect(csvCall).toBeGreaterThanOrEqual(0)
    const init = fetch.mock.calls[csvCall]?.[1] as RequestInit | undefined
    expect(new Headers(init?.headers).get('Authorization')).toBe('Bearer jwt-token')
    expect((click.mock.contexts[0] as HTMLAnchorElement).download).toBe('oshpazlar.csv')
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:csv')
    click.mockRestore()
  })

  it('creates a one-time invite link for the owner', async () => {
    const { calls } = mockApi([
      ...cooksRoutes(),
      {
        method: 'POST',
        path: '/api/admin/invites',
        respond: () =>
          json({ id: 1, type: 'cook', link: 'https://t.me/oshpazim_bot?start=c_abc', expiresAt: '2026-12-11T10:00:00Z' }),
      },
    ])
    renderApp('/cooks', 'owner')
    await screen.findByRole('table', { name: t('cooks.table') })

    fireEvent.click(screen.getByRole('button', { name: t('invite.button') }))

    expect(await screen.findByDisplayValue('https://t.me/oshpazim_bot?start=c_abc')).toBeInTheDocument()
    expect(calls.find((call) => call.url === '/api/admin/invites')?.body).toEqual({ type: 'cook' })
    expect(screen.getByRole('button', { name: t('invite.copy') })).toBeInTheDocument()
  })
})
