import { fireEvent, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { dashboard } from '../../test/fixtures.ts'
import { json, mockApi, normalized, problem, renderApp } from '../../test/renderApp.tsx'

describe('DashboardPage', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
  })

  it('renders the KPIs and the attention rows linking to the cook', async () => {
    const { calls } = mockApi([{ path: '/api/admin/dashboard', respond: () => json(dashboard) }])
    renderApp('/')

    expect(await screen.findByText(t('kpi.ordersToday'))).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 1, name: t('dashboard.title') })).toBeInTheDocument()
    const kpis = within(screen.getByRole('region', { name: t('dashboard.kpis') }))
    expect(kpis.getByText('87')).toBeInTheDocument()
    expect(kpis.getByText(normalized(formatMoney(3_480_000)))).toBeInTheDocument()
    expect(kpis.getByText(normalized(formatMoney(1_250_000)))).toBeInTheDocument()
    expect(kpis.getByText(t('kpi.activeWeek', { active: 3, total: 6 }))).toBeInTheDocument()
    expect(kpis.getByText(t('kpi.overdueCooks', { count: 1 }))).toBeInTheDocument()
    expect(
      screen.getByRole('table', { name: `${t('chart.platformTitle')}: ${t('chart.table')}` }),
    ).toBeInTheDocument()
    expect(screen.getByText(/ \d+,\d ta faol oshpaz/)).toBeInTheDocument()

    const attention = screen.getByRole('table', { name: t('attention.title') })
    const noMenuRow = within(attention).getByText(t('attention.no_menu', { days: 3 })).closest('tr')
    expect(noMenuRow).not.toBeNull()
    expect(within(noMenuRow as HTMLElement).getByRole('link', { name: 'Dilnoza opa' })).toHaveAttribute(
      'href',
      '/cooks/5',
    )
    expect(
      within(attention).getByText(normalized(t('attention.payment_overdue', { amount: formatMoney(99_000) }))),
    ).toBeInTheDocument()
    expect(within(attention).getByText(t('attention.bot_removed', { group: 'IT Park' }))).toBeInTheDocument()
    expect(within(attention).getByText(t('attention.platformBot'))).toBeInTheDocument()
    expect(within(attention).getByText(t('attention.errors', { count: 7 }))).toBeInTheDocument()

    expect(calls[0]?.url).toBe('/api/admin/dashboard')
  })

  it('sends the admin token', async () => {
    const { fetch } = mockApi([{ path: '/api/admin/dashboard', respond: () => json(dashboard) }])
    renderApp('/')

    await screen.findByText(t('kpi.ordersToday'))
    const init = fetch.mock.calls[0]?.[1] as RequestInit | undefined
    expect(new Headers(init?.headers).get('Authorization')).toBe('Bearer jwt-token')
  })

  it('shows "Hammasi joyida" when nothing needs attention', async () => {
    mockApi([{ path: '/api/admin/dashboard', respond: () => json({ ...dashboard, attention: [] }) }])
    renderApp('/')

    expect(await screen.findByText(t('attention.empty'))).toBeInTheDocument()
    expect(screen.queryByRole('table', { name: t('attention.title') })).not.toBeInTheDocument()
  })

  it('offers a retry when the dashboard fails to load', async () => {
    let fail = true
    mockApi([
      { path: '/api/admin/dashboard', respond: () => (fail ? problem(500) : json(dashboard)) },
    ])
    renderApp('/')

    const retry = await screen.findByRole('button', { name: t('common.retry') })
    fail = false
    fireEvent.click(retry)

    expect(await screen.findByText(t('kpi.ordersToday'))).toBeInTheDocument()
  })

  it('returns to the login page when the session has expired', async () => {
    vi.stubEnv('VITE_PLATFORM_BOT_USERNAME', 'preppa_platform_bot')
    mockApi([{ path: '/api/admin/dashboard', respond: () => new Response(null, { status: 401 }) }])
    renderApp('/')

    expect(await screen.findByText(t('login.error.expired'))).toBeInTheDocument()
    expect(sessionStorage.getItem('preppa.admin.session')).toBeNull()
    vi.unstubAllEnvs()
  })
})
