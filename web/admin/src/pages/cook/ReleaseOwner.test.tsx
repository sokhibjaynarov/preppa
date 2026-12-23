import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { CookDetail, HandoverState } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { activity, cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

// Cook handover PR3 (docs/superpowers/specs/2026-12-10-cook-handover.md §4 "Mavjud oshpazni o'tkazish"): "Egasini
// bo'shatish" asks for a reason, then the card shows the cook as ownerless with its handover card.

const owned = cookDetail({ id: 9, name: 'Ixlos food', hasOwner: true })
const none: HandoverState = {
  state: 'none', inviteId: null, createdByName: null, createdAt: null, expiresAt: null, expectedPhone: null,
  usedAt: null, usedByName: null, usedByUsername: null,
}

function routes(detail: () => CookDetail, extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/cooks/9', respond: () => json(detail()) },
    { path: '/api/admin/cooks/9/activity', respond: () => json(activity) },
    { path: '/api/admin/cooks/9/handover', respond: () => json(none) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('Egasini bo‘shatish', () => {
  it('the owner releases a cook with a reason; the card turns ownerless with the handover card', async () => {
    let detail = owned
    const { calls } = mockApi(
      routes(() => detail, [
        {
          method: 'POST',
          path: '/api/admin/cooks/9/release-owner',
          respond: () => {
            detail = cookDetail({ ...owned, hasOwner: false, telegramUsername: null, telegramLink: null })
            return json(detail)
          },
        },
      ]),
    )
    renderApp('/cooks/9', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('cook.release.button') }))
    const dialog = within(await screen.findByRole('dialog'))
    expect(dialog.getByText(t('cook.release.next'))).toBeInTheDocument()
    const submit = dialog.getByRole('button', { name: t('cook.release.submit') })
    expect(submit).toHaveAttribute('aria-disabled', 'true')
    fireEvent.change(dialog.getByLabelText(new RegExp(t('cook.reason'))), { target: { value: 'Ixlos boshqa oshpazga o‘tadi' } })
    fireEvent.click(submit)

    await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ reason: 'Ixlos boshqa oshpazga o‘tadi' }))
    const card = within(await screen.findByRole('region', { name: t('cook.handover.title') }))
    expect(card.getByText(t('cook.handover.descriptionWithBot', { bot: `@${owned.botUsername}` }))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('cook.release.button') })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: t('cook.handover.button') })).toBeInTheDocument()
  })

  it('an unpaid invoice refuses the release: the dialog says how many and what to do, and keeps the reason', async () => {
    mockApi(
      routes(() => owned, [
        {
          method: 'POST',
          path: '/api/admin/cooks/9/release-owner',
          respond: () => json({ title: 'open_invoices', status: 409, code: 'open_invoices', count: 2 }, 409),
        },
      ]),
    )
    renderApp('/cooks/9', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('cook.release.button') }))
    const dialog = within(await screen.findByRole('dialog'))
    const reason = dialog.getByLabelText(new RegExp(t('cook.reason')))
    fireEvent.change(reason, { target: { value: 'Ixlos boshqa oshpazga o‘tadi' } })
    fireEvent.click(dialog.getByRole('button', { name: t('cook.release.submit') }))

    expect(await dialog.findByText(t('cook.release.openInvoices', { count: 2 }))).toBeInTheDocument()
    expect(dialog.queryByText(t('cook.action.failed'))).not.toBeInTheDocument()
    expect(reason).toHaveValue('Ixlos boshqa oshpazga o‘tadi')
    // Nothing is locked: after the invoices are closed the same click works.
    expect(dialog.getByRole('button', { name: t('cook.release.submit') })).not.toHaveAttribute('aria-disabled', 'true')
  })

  it('a cook that has no owner any more is not released again: the dialog says so and the card is read again', async () => {
    let detail = owned
    mockApi(
      routes(() => detail, [
        {
          method: 'POST',
          path: '/api/admin/cooks/9/release-owner',
          respond: () => {
            // The first try went through and its answer was lost.
            detail = cookDetail({ ...owned, hasOwner: false, telegramUsername: null, telegramLink: null })
            return json({ title: 'cook_has_no_owner', status: 409 }, 409)
          },
        },
      ]),
    )
    renderApp('/cooks/9', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('cook.release.button') }))
    const dialog = within(await screen.findByRole('dialog'))
    fireEvent.change(dialog.getByLabelText(new RegExp(t('cook.reason'))), { target: { value: 'Ixlos boshqa oshpazga o‘tadi' } })
    fireEvent.click(dialog.getByRole('button', { name: t('cook.release.submit') }))

    expect(await dialog.findByText(t('cook.release.already'))).toBeInTheDocument()
    expect(await screen.findByRole('region', { name: t('cook.handover.title') })).toBeInTheDocument()
  })

  it('support does not get the button, and an ownerless cook has none either', async () => {
    mockApi(routes(() => owned))
    const support = renderApp('/cooks/9', 'support')
    await screen.findByRole('heading', { level: 1, name: 'Ixlos food' })
    expect(screen.queryByRole('button', { name: t('cook.release.button') })).not.toBeInTheDocument()
    support.unmount()

    mockApi(routes(() => cookDetail({ ...owned, hasOwner: false })))
    renderApp('/cooks/9', 'owner')
    await screen.findByRole('heading', { level: 1, name: 'Ixlos food' })
    expect(screen.queryByRole('button', { name: t('cook.release.button') })).not.toBeInTheDocument()
  })
})
