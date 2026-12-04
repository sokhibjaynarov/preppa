import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookDetail } from '../../api/types.ts'
import { formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { activity, cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, normalized, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

function cookRoutes(detail: CookDetail = cookDetail(), extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: `/api/admin/cooks/${detail.id}`, respond: () => json(detail) },
    { path: `/api/admin/cooks/${detail.id}/activity`, respond: () => json(activity) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('CookPage', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
  })

  it('shows the header and the "Umumiy" facts', async () => {
    mockApi(cookRoutes())
    renderApp('/cooks/5', 'support')

    expect(await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })).toBeInTheDocument()
    expect(screen.getByText(t('status.trial'))).toBeInTheDocument()
    expect(screen.getByRole('link', { name: new RegExp(t('cook.telegram', { username: 'dilnoza' })) })).toHaveAttribute(
      'href',
      'https://t.me/dilnoza',
    )
    expect(
      screen.getByRole('link', { name: new RegExp(t('cook.bot', { username: 'dilnoza_oshxona_bot' })) }),
    ).toHaveAttribute('href', 'https://t.me/dilnoza_oshxona_bot')
    expect(screen.getByRole('tab', { name: t('cook.tab.umumiy') })).toHaveAttribute('aria-selected', 'true')
    expect(screen.getByText('Chilonzor')).toBeInTheDocument()
  })

  it('switches to "Faollik" and shows the activity data', async () => {
    const { calls } = mockApi(cookRoutes())
    renderApp('/cooks/5')
    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
    expect(calls.some((call) => call.url.endsWith('/activity'))).toBe(false)

    fireEvent.click(screen.getByRole('tab', { name: t('cook.tab.faollik') }))

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.faollik') })
    expect(await within(panel).findByText(t('activity.uniqueCustomers'))).toBeInTheDocument()
    expect(within(panel).getByText('17')).toBeInTheDocument()
    expect(within(panel).getAllByText(normalized(formatMoney(40_000))).length).toBeGreaterThan(0)
    const menus = within(panel).getByRole('table', { name: t('activity.menus') })
    expect(within(menus).getByText(t('menuStatus.delivered'))).toBeInTheDocument()
    const dishes = within(panel).getByRole('table', { name: t('activity.topDishes') })
    expect(within(dishes).getByText('Palov')).toBeInTheDocument()
    expect(window.location.search).toBe('?tab=faollik')
    expect(screen.getByRole('tab', { name: t('cook.tab.faollik') })).toHaveAttribute('aria-selected', 'true')
  })

  it('shows Astryx’s own field marks in Uzbek, not English', async () => {
    mockApi(cookRoutes())
    renderApp('/cooks/5')
    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })

    expect((await screen.findAllByText('Ixtiyoriy')).length).toBeGreaterThan(0)
    expect(screen.getByText('Majburiy')).toBeInTheDocument()
    expect(screen.queryByText('Optional')).not.toBeInTheDocument()
    expect(screen.queryByText('Required')).not.toBeInTheDocument()
  })

  it('opens the tab named in the URL', async () => {
    mockApi(cookRoutes())
    renderApp('/cooks/5?tab=faollik')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.faollik') })
    expect(await within(panel).findByText('Palov')).toBeInTheDocument()
  })

  it('saves the owner’s edit with every field in the PUT body', async () => {
    const saved = cookDetail({ status: 'active', planId: 2, planName: 'Pro', source: 'tanish', notes: 'Yangi izoh' })
    const { calls } = mockApi(
      cookRoutes(cookDetail(), [{ method: 'PUT', path: '/api/admin/cooks/5', respond: () => json(saved) }]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.edit.title') })

    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.source')) }), {
      target: { value: ' tanish ' },
    })
    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.notes')) }), {
      target: { value: 'Yangi izoh' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('cook.edit.save') }))

    await waitFor(() => expect(calls.some((call) => call.method === 'PUT')).toBe(true))
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      status: 'trial',
      planId: 1,
      source: 'tanish',
      notes: 'Yangi izoh',
    })
    expect(await screen.findByText(t('status.active'))).toBeInTheDocument()
  })

  it('sends null for an emptied source and notes', async () => {
    const { calls } = mockApi(
      cookRoutes(cookDetail(), [
        { method: 'PUT', path: '/api/admin/cooks/5', respond: () => json(cookDetail({ source: null, notes: null })) },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.edit.title') })

    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.source')) }), {
      target: { value: '' },
    })
    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.notes')) }), {
      target: { value: '   ' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('cook.edit.save') }))

    await waitFor(() =>
      expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
        status: 'trial',
        planId: 1,
        source: null,
        notes: null,
      }),
    )
  })

  it('shows the server’s field errors next to the field', async () => {
    mockApi(
      cookRoutes(cookDetail(), [
        {
          method: 'PUT',
          path: '/api/admin/cooks/5',
          respond: () => problem(400, { source: ['Lowercase letters, digits and _ only, up to 32.'] }),
        },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.edit.title') })

    fireEvent.change(within(form).getByRole('textbox', { name: new RegExp(t('cook.edit.source')) }), {
      target: { value: 'OLX!' },
    })
    fireEvent.click(within(form).getByRole('button', { name: t('cook.edit.save') }))

    expect(await within(form).findByText(t('cook.edit.invalid'))).toBeInTheDocument()
    expect(within(form).getByText('Lowercase letters, digits and _ only, up to 32.')).toBeInTheDocument()
  })

  it('extends the trial for the owner', async () => {
    const { calls } = mockApi(
      cookRoutes(cookDetail(), [
        {
          method: 'POST',
          path: '/api/admin/cooks/5/extend-trial',
          respond: () => json(cookDetail({ trialEndsAt: '2026-12-17T19:00:00Z' })),
        },
      ]),
    )
    renderApp('/cooks/5', 'owner')
    const form = await screen.findByRole('form', { name: t('cook.trial.title') })

    fireEvent.click(within(form).getByRole('button', { name: t('cook.trial.submit') }))

    await waitFor(() =>
      expect(calls.find((call) => call.url === '/api/admin/cooks/5/extend-trial')?.body).toEqual({ days: 7 }),
    )
  })

  it('hides "Sinovni uzaytirish" when the cook is not on trial', async () => {
    mockApi(cookRoutes(cookDetail({ status: 'active' })))
    renderApp('/cooks/5', 'owner')

    await screen.findByRole('form', { name: t('cook.edit.title') })
    expect(screen.queryByRole('form', { name: t('cook.trial.title') })).not.toBeInTheDocument()
  })

  it('shows "not found" for an unknown cook', async () => {
    mockApi([{ path: '/api/admin/plans', respond: () => json(plans) }])
    renderApp('/cooks/999')

    expect(await screen.findByRole('heading', { name: t('cook.notFound') })).toBeInTheDocument()
  })
})
