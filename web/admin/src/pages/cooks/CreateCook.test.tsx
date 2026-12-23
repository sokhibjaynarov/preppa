import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { CookListItem } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { activity, cookDetail, cookItem, plans } from '../../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

// Cook handover PR1 (docs/superpowers/specs/2026-12-10-cook-handover.md, designs 01/02/03a): the platform owner
// makes a cook with no owner and no bot; lists and the card flag it "Egasi yo'q".

function listRoutes(items: CookListItem[] = [cookItem()]): ApiRoute[] {
  return [
    { path: '/api/admin/cooks', respond: () => json({ items, sources: [] }) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

const created = cookDetail({
  id: 77,
  name: 'Ixlos food',
  district: 'Yunusobod',
  phone: null,
  planId: null,
  planName: null,
  trialEndsAt: null,
  source: 'admin',
  notes: null,
  telegramUsername: null,
  botUsername: null,
  telegramLink: null,
  hasOwner: false,
})

describe('Create cook (owner)', () => {
  it('shows "Oshpaz yaratish" to the owner only', async () => {
    mockApi(listRoutes())
    renderApp('/cooks', 'support')
    await screen.findByRole('table', { name: t('cooks.table') })
    expect(screen.queryByRole('button', { name: t('createCook.button') })).not.toBeInTheDocument()
  })

  it('sends name and district as a form and opens the new cook', async () => {
    const { calls } = mockApi([
      ...listRoutes(),
      { method: 'POST', path: '/api/admin/cooks', respond: () => json(created, 201) },
      { path: '/api/admin/cooks/77', respond: () => json(created) },
      { path: '/api/admin/cooks/77/activity', respond: () => json(activity) },
    ])
    renderApp('/cooks', 'owner')
    await screen.findByRole('table', { name: t('cooks.table') })

    fireEvent.click(screen.getByRole('button', { name: t('createCook.button') }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText(new RegExp(t('createCook.name'))), { target: { value: '  Ixlos food ' } })
    fireEvent.change(within(dialog).getByLabelText(new RegExp(t('createCook.district'))), { target: { value: 'Yunusobod' } })
    fireEvent.click(within(dialog).getByRole('button', { name: t('createCook.submit') }))

    await waitFor(() => expect(window.location.pathname).toBe('/cooks/77'))
    const post = calls.find((call) => call.method === 'POST' && call.url === '/api/admin/cooks')
    expect(post?.body).toEqual({ name: 'Ixlos food', district: 'Yunusobod' })
    expect(await screen.findByRole('heading', { level: 1, name: 'Ixlos food' })).toBeInTheDocument()
    // In the header and on the "Topshirish" card.
    expect(screen.getAllByText(t('cooks.ownerless'))).toHaveLength(2)
    // No trial runs before the handover, so there is none to extend.
    expect(screen.queryByRole('heading', { name: t('cook.trial.title') })).not.toBeInTheDocument()
  })

  it('keeps the dialog open with the server’s field errors', async () => {
    mockApi([
      ...listRoutes(),
      { method: 'POST', path: '/api/admin/cooks', respond: () => problem(400, { name: ['64 belgidan oshmasin.'] }) },
    ])
    renderApp('/cooks', 'owner')
    await screen.findByRole('table', { name: t('cooks.table') })

    fireEvent.click(screen.getByRole('button', { name: t('createCook.button') }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText(new RegExp(t('createCook.name'))), { target: { value: 'x'.repeat(10) } })
    fireEvent.change(within(dialog).getByLabelText(new RegExp(t('createCook.district'))), { target: { value: 'Yunusobod' } })
    fireEvent.click(within(dialog).getByRole('button', { name: t('createCook.submit') }))

    expect(await within(dialog).findByText(t('common.serverRejected', { detail: '64 belgidan oshmasin.' }))).toBeInTheDocument()
    expect(window.location.pathname).toBe('/cooks')
  })

  it('does not send an empty name or district', async () => {
    const { calls } = mockApi(listRoutes())
    renderApp('/cooks', 'owner')
    await screen.findByRole('table', { name: t('cooks.table') })

    fireEvent.click(screen.getByRole('button', { name: t('createCook.button') }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText(new RegExp(t('createCook.name'))), { target: { value: '   ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: t('createCook.submit') }))

    expect(await within(dialog).findAllByText(t('createCook.required'))).toHaveLength(2)
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
  })
})

describe('Ownerless flag', () => {
  it('marks only the cooks without an owner in the list', async () => {
    mockApi(listRoutes([cookItem({ hasOwner: true }), cookItem({ id: 6, name: 'Ixlos food', hasOwner: false })]))
    renderApp('/cooks', 'support')

    const table = await screen.findByRole('table', { name: t('cooks.table') })
    expect(within(table).getAllByText(t('cooks.ownerless'))).toHaveLength(1)
    const row = within(table).getByRole('link', { name: 'Ixlos food' }).closest('tr')!
    expect(within(row).getByText(t('cooks.ownerless'))).toBeInTheDocument()
  })

  it('does not flag an owned cook’s card', async () => {
    const owned = cookDetail({ hasOwner: true })
    mockApi([
      { path: '/api/admin/cooks/5', respond: () => json(owned) },
      { path: '/api/admin/cooks/5/activity', respond: () => json(activity) },
      { path: '/api/admin/plans', respond: () => json(plans) },
    ])
    renderApp('/cooks/5', 'support')

    await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
    expect(screen.queryByText(t('cooks.ownerless'))).not.toBeInTheDocument()
  })
})
