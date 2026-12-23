import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Broadcast, HandoverState } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import { cookDetail, plans } from '../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../test/renderApp.tsx'

afterEach(() => vi.useRealTimers())

const ownerless = cookDetail({ id: 77, hasOwner: false, phone: null, trialEndsAt: null })
const none: HandoverState = {
  state: 'none', inviteId: null, createdByName: null, createdAt: null, expiresAt: null, expectedPhone: null,
  usedAt: null, usedByName: null, usedByUsername: null,
}

it('"Oshpazga topshirish" opens the Umumiy tab and its phone field from any tab', async () => {
  mockApi([
    { path: '/api/admin/cooks/77', respond: () => json(ownerless) },
    { path: '/api/admin/cooks/77/handover', respond: () => json(none) },
    { path: '/api/admin/cooks/77/bot', respond: () => json({ bot: null, groups: [] }) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ])
  renderApp('/cooks/77?tab=bot', 'owner')

  fireEvent.click(await screen.findByRole('button', { name: t('cook.handover.button') }))

  await waitFor(() => expect(screen.getByLabelText(t('cook.handover.phone'))).toHaveFocus())
  expect(window.location.search).toBe('')
})

const draft: Broadcast = {
  id: 9, text: 'Qoralama matni', audience: 'trial', status: 'draft', recipientCount: 3, tested: true,
  testedAt: '2026-12-04T08:00:00Z', createdAt: '2026-12-04T07:00:00Z', startedAt: null, sent: 0, failed: 0, pending: 0,
}

describe('continuing a broadcast draft', () => {
  const routes: ApiRoute[] = [
    { path: '/api/admin/broadcasts', respond: () => json([draft]) },
    { method: 'PUT', path: '/api/admin/broadcasts/9', respond: () => json({ id: 9, recipientCount: 3 }) },
  ]

  it('opens it in the composer with its text and audience; a change needs a new test', async () => {
    const { calls } = mockApi(routes)
    renderApp('/broadcasts', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))

    const text = screen.getByRole('textbox', { name: new RegExp(t('broadcasts.text')) })
    expect(text).toHaveValue('Qoralama matni')
    expect(text).toHaveFocus()
    expect(screen.getByRole('combobox', { name: new RegExp(t('broadcasts.audience')) })).toHaveTextContent(
      t('broadcastAudience.trial'),
    )
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true')

    fireEvent.change(text, { target: { value: 'Qoralama matni 2' } })
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))
    await waitFor(() =>
      expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({ text: 'Qoralama matni 2', audience: 'trial' }),
    )
    // Saved, but another text than the one that was tested.
    await screen.findByText(t('broadcasts.saved'))
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
  })

  it('a draft that was never tested is not ready to send', async () => {
    mockApi([{ path: '/api/admin/broadcasts', respond: () => json([{ ...draft, tested: false, testedAt: null }]) }])
    renderApp('/broadcasts', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))

    expect(screen.getByRole('textbox', { name: new RegExp(t('broadcasts.text')) })).toHaveValue('Qoralama matni')
    expect(screen.getByRole('button', { name: t('broadcasts.test') })).not.toHaveAttribute('aria-disabled', 'true')
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
  })
})

it('the age of a webhook check grows while the page stays open', async () => {
  vi.useFakeTimers({ shouldAdvanceTime: true })
  vi.setSystemTime(new Date('2026-12-05T05:00:00Z'))
  mockApi([
    {
      path: '/api/admin/monitoring',
      respond: () =>
        json({
          webhooks: [
            {
              botId: 1, checkedAt: '2026-12-05T04:59:00Z', urlMatches: true, pendingUpdateCount: 0, lastErrorAt: null,
              lastErrorMessage: null, checkError: null, botUsername: 'b_bot', cookId: 1, cookName: 'A',
            },
          ],
          outbox: { pending: 0, oldestPendingAt: null, failedLastDay: 0 }, jobs: { available: false, items: [] },
        }),
    },
  ])
  renderApp('/monitoring', 'support')
  expect(await screen.findByText(t('bot.webhook.checked', { minutes: 1 }))).toBeInTheDocument()

  await act(() => vi.advanceTimersByTimeAsync(2 * 60_000))

  expect(screen.getByText(t('bot.webhook.checked', { minutes: 3 }))).toBeInTheDocument()
})

it('the cook search keeps a space typed between two words', async () => {
  const { calls } = mockApi([
    { path: '/api/admin/cooks', respond: () => json({ items: [], sources: [] }) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ])
  renderApp('/cooks', 'owner')
  const search = await screen.findByRole('searchbox', { name: t('cooks.search') })

  fireEvent.change(search, { target: { value: 'Dil ' } })
  await waitFor(() => expect(calls.some((call) => call.url === '/api/admin/cooks?q=Dil')).toBe(true))
  await act(() => new Promise((resolve) => setTimeout(resolve, 100)))

  expect(search).toHaveValue('Dil ')
})
