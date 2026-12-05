import { fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../i18n/index.ts'
import { cookDetail, cookItem, dashboard, plans } from '../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../test/renderApp.tsx'

const routes: ApiRoute[] = [
  { path: '/api/admin/dashboard', respond: () => json(dashboard) },
  { path: '/api/admin/cooks', respond: () => json({ items: [cookItem()], sources: [] }) },
  { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
  { path: '/api/admin/plans', respond: () => json(plans) },
]

describe('owner and support', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
    vi.restoreAllMocks()
  })

  it('support sees no Hangfire, no invite and a read-only cook card', async () => {
    mockApi(routes)
    renderApp('/cooks/5', 'support')

    expect(await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('nav.hangfire') })).not.toBeInTheDocument()
    expect(screen.queryByRole('form', { name: t('cook.edit.title') })).not.toBeInTheDocument()
    expect(screen.queryByRole('form', { name: t('cook.trial.title') })).not.toBeInTheDocument()
    expect(screen.getByText('Tushlik 12:00 da')).toBeInTheDocument()

    fireEvent.click(screen.getByRole('link', { name: t('nav.cooks') }))
    await screen.findByRole('link', { name: 'Dilnoza opa' })
    expect(screen.queryByRole('button', { name: t('invite.button') })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: t('cooks.export') })).toBeInTheDocument()
  })

  it('support sees Buyurtmalar, Monitoring, Audit but not Xabarnoma, Sozlamalar, Billing', async () => {
    mockApi(routes)
    renderApp('/', 'support')

    await screen.findByRole('link', { name: t('nav.orders') })
    expect(screen.getByRole('link', { name: t('nav.monitoring') })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: t('nav.audit') })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t('nav.broadcasts') })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t('nav.settings') })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t('nav.billing') })).not.toBeInTheDocument()
  })

  it('owner sees Xabarnoma, Sozlamalar and Billing as well', async () => {
    mockApi(routes)
    renderApp('/', 'owner')

    await screen.findByRole('link', { name: t('nav.orders') })
    for (const key of ['nav.broadcasts', 'nav.settings', 'nav.billing'] as const) {
      expect(screen.getByRole('link', { name: t(key) })).toBeInTheDocument()
    }
  })

  it('owner sees Hangfire, invite and the edit form', async () => {
    mockApi(routes)
    renderApp('/cooks/5', 'owner')

    expect(await screen.findByRole('form', { name: t('cook.edit.title') })).toBeInTheDocument()
    expect(screen.getByRole('form', { name: t('cook.trial.title') })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: t('nav.hangfire') })).toBeInTheDocument()

    fireEvent.click(screen.getByRole('link', { name: t('nav.cooks') }))
    expect(await screen.findByRole('button', { name: t('invite.button') })).toBeInTheDocument()
  })

  it('owner opens Hangfire after the cookie session is set', async () => {
    const tab = { opener: {} as unknown, location: { href: 'about:blank' }, close: vi.fn() }
    const open = vi.spyOn(window, 'open').mockImplementation(() => tab as unknown as Window)
    const { calls } = mockApi([
      ...routes,
      { method: 'POST', path: '/api/admin/hangfire-session', respond: () => new Response(null, { status: 204 }) },
    ])
    renderApp('/', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('nav.hangfire') }))

    // The tab opens within the click (not blocked as a pop-up), then goes to the dashboard once the cookie is set.
    expect(open).toHaveBeenCalledWith('about:blank', '_blank')
    await waitFor(() => expect(tab.location.href).toBe('/api/admin/hangfire'))
    expect(tab.opener).toBeNull()
    expect(tab.close).not.toHaveBeenCalled()
    expect(calls.some((call) => call.method === 'POST' && call.url === '/api/admin/hangfire-session')).toBe(true)
  })

  it('signs out from the navigation', async () => {
    vi.stubEnv('VITE_PLATFORM_BOT_USERNAME', 'oshpazim_platform_bot')
    mockApi(routes)
    renderApp('/', 'support')

    fireEvent.click(await screen.findByRole('button', { name: t('nav.signOut') }))

    expect(await screen.findByRole('heading', { level: 1, name: t('login.title') })).toBeInTheDocument()
    expect(sessionStorage.getItem('oshpazim.admin.session')).toBeNull()
    vi.unstubAllEnvs()
  })
})
