import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import { cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

const audit = {
  items: [
    {
      id: 3,
      createdAt: '2026-12-04T05:00:00Z',
      actorType: 'owner',
      actorName: 'Sardor',
      courierName: null,
      cookId: 5,
      cookName: 'Dilnoza',
      impersonating: true,
      action: 'impersonation.write',
      entity: 'impersonation_session',
      entityId: '9',
      reason: 'Mijoz yordam so‘radi',
      before: null,
      after: { session_id: 9 },
    },
    {
      id: 2,
      createdAt: '2026-12-04T04:00:00Z',
      actorType: 'courier',
      actorName: null,
      courierName: 'Anvar kuryer',
      cookId: 5,
      cookName: 'Dilnoza',
      impersonating: false,
      action: 'payment_marked',
      entity: 'order',
      entityId: '4',
      reason: null,
      before: null,
      after: null,
    },
    {
      id: 1,
      createdAt: '2026-12-04T03:00:00Z',
      actorType: 'system',
      actorName: null,
      courierName: null,
      cookId: null,
      cookName: null,
      impersonating: false,
      action: 'something.new',
      entity: null,
      entityId: null,
      reason: null,
      before: null,
      after: null,
    },
  ],
  total: 3,
}

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/audit', respond: () => json(audit) },
    { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('Audit log page', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('support sees labels, the impersonation reason, the courier and an unknown action as its code', async () => {
    mockApi(routes())
    renderApp('/audit', 'support')

    const table = await screen.findByRole('table', { name: t('audit.table') })
    expect(within(table).getByText(t('audit.action.impersonation.write'))).toBeInTheDocument()
    expect(within(table).getByText('Mijoz yordam so‘radi')).toBeInTheDocument()
    expect(within(table).getByText('Sardor')).toBeInTheDocument()
    expect(within(table).getByText('Anvar kuryer')).toBeInTheDocument()
    expect(within(table).getByText(t('audit.action.payment_marked'))).toBeInTheDocument()
    expect(within(table).getByText('something.new')).toBeInTheDocument()
  })

  it('says in words why the server changed something, and leaves what an admin typed as it is', async () => {
    const row = (id: number, extra: object) => ({
      id, createdAt: '2026-12-04T05:00:00Z', actorType: 'system', actorName: null, courierName: null, cookId: 5, cookName: 'Dilnoza',
      impersonating: false, action: 'cook.status_auto', entity: 'cooks', entityId: '5', reason: null, before: { status: 'active' }, after: null,
      ...extra,
    })
    const items = [
      // The server keeps the reason of an automatic status change in `after`; an owner's "to'landi" causes one too.
      row(9, { after: { status: 'churned', reason: 'inactive' } }),
      row(8, { after: { status: 'past_due', reason: 'invoice_overdue' } }),
      row(7, { actorType: 'owner', after: { status: 'active', reason: 'invoice_paid' } }),
      row(6, { actorType: 'owner', after: { status: 'active', reason: 'invoice_cancelled' } }),
      row(5, { actorType: 'cook', action: 'cook.handover_rejected', reason: 'has_cook' }),
      row(4, { actorType: 'owner', action: 'cook.extend_trial', reason: '+14 days' }),
      row(3, { actorType: 'owner', action: 'cook.block', reason: 'inactive' }),
      row(2, { actorType: 'owner', action: 'invoice.cancel', after: { status: 'cancelled', reason: 'Xato tarif' } }),
      // A code this panel does not know yet.
      row(1, { after: { status: 'active', reason: 'something_new' } }),
      // Support's copy: the reason can be about an invoice, so the server takes it out.
      row(0, { after: { status: 'churned' } }),
    ]
    mockApi(routes([{ path: '/api/admin/audit', respond: () => json({ items, total: items.length }) }]))
    renderApp('/audit', 'owner')

    const table = await screen.findByRole('table', { name: t('audit.table') })
    const column = within(table).getAllByRole('columnheader').findIndex((header) => header.textContent === t('audit.col.reason'))
    const reasons = within(table).getAllByRole('row').slice(1).map((line) => within(line).getAllByRole('cell')[column]?.textContent)
    expect(reasons).toEqual([
      '30 kundan beri faol emas',
      "Hisob-faktura muddati o'tgan",
      "Hisob-faktura to'landi",
      'Hisob-faktura bekor qilindi',
      'Havolani ochgan odamda oshpaz hisobi bor',
      '+14 kun',
      'inactive',
      'Xato tarif',
      'something_new',
      '—',
    ])
  })

  it('keeps the before/after JSON out of the page until the row is expanded', async () => {
    mockApi(routes())
    renderApp('/audit', 'support')
    const table = await screen.findByRole('table', { name: t('audit.table') })

    expect(within(table).queryByText(/session_id/)).not.toBeInTheDocument()

    const trigger = within(table).getByRole('button', { name: t('audit.col.details') })
    expect(trigger).toHaveAttribute('aria-expanded', 'false')
    fireEvent.click(trigger)

    expect(await within(table).findByText(/session_id/)).toBeInTheDocument()
    expect(trigger).toHaveAttribute('aria-expanded', 'true')
  })

  it('filters by an action picked from the list, by its label', async () => {
    const { calls } = mockApi(routes())
    renderApp('/audit', 'owner')
    const action = await screen.findByRole('combobox', { name: t('audit.filter.action') })
    expect(screen.queryByRole('textbox', { name: t('audit.filter.action') })).not.toBeInTheDocument()

    fireEvent.click(action)
    fireEvent.click(await screen.findByRole('option', { name: t('audit.action.cook.block') }))

    await waitFor(() => expect(calls.some((call) => call.url === '/api/admin/audit?action=cook.block')).toBe(true))
  })

  it('shows the date filters in Uzbek', async () => {
    mockApi(routes())
    renderApp('/audit', 'owner')
    const from = await screen.findByRole('combobox', { name: t('audit.filter.from') })

    expect(from).toHaveAttribute('placeholder', 'Sanani tanlang')
    expect(screen.queryByText(/Select a date|Open calendar/)).not.toBeInTheDocument()
    expect(screen.getAllByRole('button', { name: /Taqvimni ochish/ }).length).toBeGreaterThan(0)
  })

  it('shows an empty state', async () => {
    mockApi(routes([{ path: '/api/admin/audit', respond: () => json({ items: [], total: 0 }) }]))
    renderApp('/audit', 'owner')
    expect(await screen.findByText(t('audit.empty'))).toBeInTheDocument()
  })
})

describe('cook card "Audit"', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists the cook rows, asking only for that cook', async () => {
    const { calls } = mockApi(routes())
    renderApp('/cooks/5?tab=audit', 'support')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.audit') })
    expect(await within(panel).findByText('something.new')).toBeInTheDocument()
    expect(calls.some((call) => call.url === '/api/admin/audit?cookId=5')).toBe(true)
  })
})
