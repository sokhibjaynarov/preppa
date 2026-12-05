import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import { cookBot, cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
    { path: '/api/admin/cooks/5/bot', respond: () => json(cookBot) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

describe('cook card "Bot va guruhlar"', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('support sees the tab, the bot, webhook problems and groups, but no refresh button', async () => {
    mockApi(routes())
    renderApp('/cooks/5?tab=bot', 'support')

    const panel = await screen.findByRole('tabpanel', { name: t('cook.tab.bot') })
    expect(await within(panel).findByRole('link', { name: /@dilnoza_bot/ })).toHaveAttribute('href', 'https://t.me/dilnoza_bot')
    expect(within(panel).getByText(t('bot.webhook.checked', { minutes: 7 }))).toBeInTheDocument()
    expect(within(panel).getByText(t('bot.webhook.urlMismatch'))).toBeInTheDocument()
    expect(within(panel).getByText('400 PHOTO_INVALID')).toBeInTheDocument()
    const groups = within(panel).getByRole('table', { name: t('bot.groups.table') })
    expect(within(groups).getByText('IT Park guruhi')).toBeInTheDocument()
    expect(within(groups).getByText('chat not found')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('bot.refresh') })).not.toBeInTheDocument()
  })

  it('owner confirms "Tokenni yangilash", the request goes out and a toast shows', async () => {
    const { calls } = mockApi(
      routes([{ method: 'POST', path: '/api/admin/cooks/5/bot/refresh-token', respond: () => new Response(null, { status: 202 }) }]),
    )
    renderApp('/cooks/5?tab=bot', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('bot.refresh') }))
    const dialog = await screen.findByRole('dialog')
    expect(calls.some((call) => call.method === 'POST')).toBe(false)

    fireEvent.click(within(dialog).getByRole('button', { name: t('bot.refresh.submit') }))

    await waitFor(() => expect(calls.some((call) => call.url === '/api/admin/cooks/5/bot/refresh-token')).toBe(true))
    expect(await screen.findByText(t('bot.refresh.done'))).toBeInTheDocument()
  })

  it('a cook without a bot shows the empty state', async () => {
    mockApi(routes([{ path: '/api/admin/cooks/5/bot', respond: () => json({ bot: null, groups: [] }) }]))
    renderApp('/cooks/5?tab=bot', 'support')
    expect(await screen.findByText(t('bot.empty'))).toBeInTheDocument()
  })

  it('two groups with the same title are both listed without duplicate-key warnings', async () => {
    const error = vi.spyOn(console, 'error').mockImplementation(() => {})
    const group = cookBot.groups[0]!
    mockApi(
      routes([
        {
          path: '/api/admin/cooks/5/bot',
          respond: () => json({ ...cookBot, groups: [{ ...group, id: 1, title: 'Bir xil' }, { ...group, id: 2, title: 'Bir xil' }] }),
        },
      ]),
    )
    renderApp('/cooks/5?tab=bot', 'support')

    const table = await screen.findByRole('table', { name: t('bot.groups.table') })
    expect(within(table).getAllByText('Bir xil')).toHaveLength(2)
    expect(error.mock.calls.flat().join(' ')).not.toMatch(/same key|unique "key"/i)
    error.mockRestore()
  })
})