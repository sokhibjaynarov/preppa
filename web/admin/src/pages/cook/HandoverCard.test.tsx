import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { AuditEntry, CookDetail, HandoverState } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { activity, cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

// Cook handover PR2 (docs/superpowers/specs/2026-12-10-cook-handover.md §4 "UI (admin)", designs 03a, 03, 06): the
// "Topshirish" card in three states; the link is shown once, from the creating answer only.

const ownerless = cookDetail({
  id: 77,
  name: 'Ixlos food',
  phone: null,
  trialEndsAt: null,
  source: 'admin',
  telegramUsername: null,
  botUsername: null,
  telegramLink: null,
  hasOwner: false,
})

const none: HandoverState = {
  state: 'none', inviteId: null, createdByName: null, createdAt: null, expiresAt: null, expectedPhone: null,
  usedAt: null, usedByName: null, usedByUsername: null,
}

const open: HandoverState = {
  ...none, state: 'open', inviteId: 31, createdByName: 'Sokhib', createdAt: '2026-12-10T14:40:00Z', expiresAt: '2026-12-17T14:40:00Z',
}

const LINK = 'https://t.me/oshpazim_test_bot?start=h_Xk3vQ9mT2uLp7aZr4NwY8c'

function routes(detail: CookDetail, state: () => HandoverState, extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: `/api/admin/cooks/${detail.id}`, respond: () => json(detail) },
    { path: `/api/admin/cooks/${detail.id}/activity`, respond: () => json(activity) },
    { path: `/api/admin/cooks/${detail.id}/handover`, respond: () => json(state()) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

async function card() {
  return within(await screen.findByRole('region', { name: t('cook.handover.title') }))
}

describe('HandoverCard', () => {
  it('ownerless, no link: the owner creates one with an optional phone, and sees it once with copy and cancel', async () => {
    let state = none
    const { calls } = mockApi(
      routes(ownerless, () => state, [
        {
          method: 'POST',
          path: '/api/admin/cooks/77/handover',
          respond: () => {
            state = open
            return json({ inviteId: 31, link: LINK, expiresAt: open.expiresAt })
          },
        },
      ]),
    )
    renderApp('/cooks/77', 'owner')

    expect(await screen.findByRole('button', { name: t('cook.handover.button') })).toBeInTheDocument()
    const region = await card()
    expect(region.getByText(t('cook.handover.description'))).toBeInTheDocument()
    fireEvent.change(region.getByLabelText(t('cook.handover.phone')), { target: { value: '90 123 45 67' } })
    fireEvent.click(region.getByRole('button', { name: t('cook.handover.create') }))

    expect(await region.findByDisplayValue(LINK)).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ expectedPhone: '90 123 45 67' })
    expect(region.getByRole('button', { name: t('cook.handover.copy') })).toBeInTheDocument()
    expect(region.getByRole('button', { name: t('cook.handover.revoke') })).toBeInTheDocument()
    expect(region.getByText(t('cook.handover.onlyOnce'))).toBeInTheDocument()
  })

  it('after a reload an open link is only a state: no link, a "new link" and cancel', async () => {
    mockApi(routes(ownerless, () => open))
    renderApp('/cooks/77', 'owner')

    const region = await card()
    expect(await region.findByText(t('cook.handover.hiddenLink'))).toBeInTheDocument()
    expect(region.queryByRole('textbox', { name: t('cook.handover.link') })).not.toBeInTheDocument()
    expect(region.getByText(new RegExp('Sokhib'))).toBeInTheDocument()
    // A replacement may be bound to a phone again: the field is there too.
    fireEvent.change(region.getByLabelText(t('cook.handover.phone')), { target: { value: '+998000000012' } })
    expect(region.getByRole('button', { name: t('cook.handover.replace') })).toBeInTheDocument()
  })

  it('cancel asks first, then deletes the invite', async () => {
    let state = open
    const { calls } = mockApi(
      routes(ownerless, () => state, [
        {
          method: 'DELETE',
          path: '/api/admin/invites/31',
          respond: () => {
            state = none
            return new Response(null, { status: 204 })
          },
        },
      ]),
    )
    renderApp('/cooks/77', 'owner')

    const region = await card()
    fireEvent.click(await region.findByRole('button', { name: t('cook.handover.revoke') }))
    const dialog = await screen.findByRole('alertdialog')
    expect(calls.some((call) => call.method === 'DELETE')).toBe(false)
    fireEvent.click(within(dialog).getByRole('button', { name: t('cook.handover.revoke') }))

    await waitFor(() => expect(calls.some((call) => call.method === 'DELETE' && call.url === '/api/admin/invites/31')).toBe(true))
    expect(await region.findByRole('button', { name: t('cook.handover.create') })).toBeInTheDocument()
  })

  it('a wrong phone shows under the field', async () => {
    mockApi(routes(ownerless, () => none, [{ method: 'POST', path: '/api/admin/cooks/77/handover', respond: () => problem(400, { expectedPhone: ['bad'] }) }]))
    renderApp('/cooks/77', 'owner')

    const region = await card()
    fireEvent.change(region.getByLabelText(t('cook.handover.phone')), { target: { value: '12' } })
    fireEvent.click(region.getByRole('button', { name: t('cook.handover.create') }))

    expect(await region.findByText(t('cook.handover.phoneInvalid'))).toBeInTheDocument()
  })

  it('support sees the state but cannot create a link', async () => {
    mockApi(routes(ownerless, () => none))
    renderApp('/cooks/77', 'support')

    const region = await card()
    expect(region.getByText(t('cook.handover.description'))).toBeInTheDocument()
    expect(region.queryByRole('button', { name: t('cook.handover.create') })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('cook.handover.button') })).not.toBeInTheDocument()
  })

  it('a handed-over cook shows owner, time, who handed it over, the bot and the history', async () => {
    const taken = cookDetail({ ...ownerless, hasOwner: true, phone: '+998 ** *** 12 34', telegramUsername: 'dilnoza_k', botUsername: 'dilnoza_food_bot' })
    const used: HandoverState = { ...open, state: 'used', usedAt: '2026-12-11T04:14:00Z', usedByName: 'Dilnoza', usedByUsername: 'dilnoza_k' }
    const entry = (id: number, action: string, actorName: string): AuditEntry => ({
      id, createdAt: '2026-12-10T14:38:00Z', actorType: 'owner', actorName, courierName: null, cookId: 77, cookName: 'Ixlos food',
      impersonating: false, action, entity: null, entityId: null, reason: null, before: null, after: null,
    })
    mockApi(
      routes(taken, () => used, [
        { path: '/api/admin/audit', respond: () => json({ items: [entry(2, 'cook.handover_accepted', 'Dilnoza'), entry(1, 'cook.handover_created', 'Sokhib')], total: 2 }) },
      ]),
    )
    renderApp('/cooks/77', 'owner')

    const region = within(await screen.findByRole('region', { name: t('cook.handover.doneTitle') }))
    expect(region.getByText(t('cook.handover.done'))).toBeInTheDocument()
    expect(region.getByText('Dilnoza (@dilnoza_k)')).toBeInTheDocument()
    expect(region.getByText('@dilnoza_food_bot')).toBeInTheDocument()
    expect(region.getByText('Sokhib')).toBeInTheDocument()
    const history = await region.findAllByText(new RegExp(t('audit.action.cook.handover_created')))
    expect(history).toHaveLength(1)
    expect(screen.queryByRole('button', { name: t('cook.handover.button') })).not.toBeInTheDocument()
  })
})
