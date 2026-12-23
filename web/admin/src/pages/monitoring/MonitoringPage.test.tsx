import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import { cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

const checkedAt = new Date(Date.now() - 4 * 60_000).toISOString()

const emptyOutbox = { pending: 0, oldestPendingAt: null, failedLastDay: 0 }

const monitoring = {
  webhooks: [
    {
      botId: 11,
      checkedAt,
      pendingUpdateCount: 9,
      lastErrorAt: '2026-12-03T05:00:00Z',
      lastErrorMessage: 'Connection timed out',
      urlMatches: false,
      checkError: null,
      botUsername: 'dilnoza_bot',
      cookId: 5,
      cookName: 'Dilnoza',
    },
    {
      botId: 1,
      checkedAt,
      pendingUpdateCount: 0,
      lastErrorAt: null,
      lastErrorMessage: null,
      urlMatches: true,
      checkError: 'getWebhookInfo failed',
      botUsername: null,
      cookId: null,
      cookName: null,
    },
  ],
  outbox: { pending: 12, oldestPendingAt: new Date(Date.now() - 40 * 60_000).toISOString(), failedLastDay: 3 },
  jobs: {
    available: true,
    items: [
      {
        id: 'close-deadlines',
        cron: '* * * * *',
        lastRunAt: '2026-12-05T05:00:00Z',
        lastState: 'Failed',
        nextRunAt: '2026-12-05T05:01:00Z',
        lastError: 'boom happened',
      },
    ],
  },
}

const botErrors = {
  items: [
    {
      createdAt: '2026-12-04T05:00:00Z',
      cookId: 5,
      cookName: 'Dilnoza',
      botId: 11,
      chatId: 77,
      method: 'sendMessage',
      errorCode: 403,
      description: 'Forbidden: bot was blocked',
    },
  ],
  total: 1,
}

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/monitoring', respond: () => json(monitoring) },
    { path: '/api/admin/bot-errors', respond: () => json(botErrors) },
    { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('Texnik monitoring page', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('support sees webhooks, jobs and bot errors, but no Hangfire button', async () => {
    mockApi(routes())
    renderApp('/monitoring', 'support')

    const webhooks = await screen.findByRole('table', { name: t('monitoring.webhooks.table') })
    expect(within(webhooks).getByText('@dilnoza_bot')).toBeInTheDocument()
    expect(within(webhooks).getByText('Dilnoza')).toBeInTheDocument()
    // A badge cuts a long text off, so it holds two words and the sentence stands under it.
    expect(within(webhooks).getByText(t('monitoring.webhooks.mismatch'))).toBeInTheDocument()
    expect(within(webhooks).getByText(t('bot.webhook.urlMismatch'))).toBeInTheDocument()
    expect(within(webhooks).getByText(t('monitoring.webhooks.failed'))).toBeInTheDocument()
    expect(within(webhooks).getByText('getWebhookInfo failed')).toBeInTheDocument()

    const jobs = await screen.findByRole('table', { name: t('monitoring.jobs.table') })
    expect(within(jobs).getByText(t('job.close-deadlines'))).toBeInTheDocument()
    expect(within(jobs).getByText('close-deadlines')).toBeInTheDocument()
    expect(within(jobs).getAllByText(t('jobState.Failed')).length).toBeGreaterThan(1)
    expect(within(jobs).getByText('boom happened')).toBeInTheDocument()

    const errors = await screen.findByRole('table', { name: t('monitoring.errors.table') })
    expect(within(errors).getByText('Forbidden: bot was blocked')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('monitoring.openHangfire') })).not.toBeInTheDocument()
  })

  it('shows the message queue, with a warning once a message waits too long', async () => {
    mockApi(routes())
    const page = renderApp('/monitoring', 'support')

    const queue = within(await screen.findByRole('region', { name: t('monitoring.outbox') }))
    expect(queue.getByText('12')).toBeInTheDocument()
    expect(queue.getByText('3')).toBeInTheDocument()
    expect(queue.getByText(t('monitoring.outbox.stuck', { minutes: '40' }))).toBeInTheDocument()
    page.unmount()

    mockApi(routes([{ path: '/api/admin/monitoring', respond: () => json({ ...monitoring, outbox: emptyOutbox }) }]))
    renderApp('/monitoring', 'support')
    const empty = within(await screen.findByRole('region', { name: t('monitoring.outbox') }))
    expect(empty.getByText('—')).toBeInTheDocument()
    expect(empty.queryByRole('status')).not.toBeInTheDocument()
  })

  it('shows that Hangfire is not running when jobs are unavailable', async () => {
    mockApi(
      routes([{ path: '/api/admin/monitoring', respond: () => json({ webhooks: [], outbox: emptyOutbox, jobs: { available: false, items: [] } }) }]),
    )
    renderApp('/monitoring', 'owner')

    expect(await screen.findByText(t('monitoring.jobs.unavailable'))).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: t('monitoring.openHangfire') })).toBeInTheDocument()
  })

  it('filters bot errors by code', async () => {
    const { calls } = mockApi(routes())
    renderApp('/monitoring', 'support')
    const code = await screen.findByRole('textbox', { name: t('errors.filter.code') })

    fireEvent.change(code, { target: { value: '403' } })

    await waitFor(() => expect(calls.some((call) => call.url === '/api/admin/bot-errors?errorCode=403')).toBe(true))
  })
})

describe('cook card "Xatolar"', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('lists the cook errors, asking only for that cook', async () => {
    const { calls } = mockApi(routes())
    renderApp('/cooks/5?tab=xatolar', 'support')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.xatolar') })
    expect(await within(panel).findByText('Forbidden: bot was blocked')).toBeInTheDocument()
    expect(calls.some((call) => call.url === '/api/admin/bot-errors?cookId=5')).toBe(true)
  })

  it('shows an empty state without errors', async () => {
    mockApi(routes([{ path: '/api/admin/bot-errors', respond: () => json({ items: [], total: 0 }) }]))
    renderApp('/cooks/5?tab=xatolar', 'support')
    expect(await screen.findByText(t('errors.empty'))).toBeInTheDocument()
  })
})
