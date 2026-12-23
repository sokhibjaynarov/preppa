import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from '../../i18n/index.ts'
import { cookBot, cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
    { path: '/api/admin/cooks/5/bot', respond: () => json(cookBot) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

const deadBot = (): ApiRoute => ({
  path: '/api/admin/cooks/5/bot',
  respond: () => json({ ...cookBot, bot: { ...cookBot.bot!, status: 'token_revoked' } }),
})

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

  it('a working bot has no "Botni uzish"; one with a dead token has, for the owner only', async () => {
    mockApi(routes())
    const working = renderApp('/cooks/5?tab=bot', 'owner')
    await screen.findByRole('button', { name: t('bot.refresh') })
    expect(screen.queryByRole('button', { name: t('bot.unlink') })).not.toBeInTheDocument()
    working.unmount()

    mockApi(routes([deadBot()]))
    const support = renderApp('/cooks/5?tab=bot', 'support')
    await screen.findByText(t('botStatus.token_revoked'))
    expect(screen.queryByRole('button', { name: t('bot.unlink') })).not.toBeInTheDocument()
    support.unmount()

    renderApp('/cooks/5?tab=bot', 'owner')
    expect(await screen.findByRole('button', { name: t('bot.unlink') })).toBeInTheDocument()
  })

  it('owner takes a dead bot off with a reason; the tab then says a new one is awaited', async () => {
    let status: 'token_revoked' | 'disabled' = 'token_revoked'
    const { calls } = mockApi(
      routes([
        {
          method: 'POST',
          path: '/api/admin/cooks/5/bot/unlink',
          respond: () => {
            status = 'disabled'
            return new Response(null, { status: 204 })
          },
        },
        { path: '/api/admin/cooks/5/bot', respond: () => json({ ...cookBot, bot: { ...cookBot.bot!, status } }) },
      ]),
    )
    renderApp('/cooks/5?tab=bot', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('bot.unlink') }))
    const dialog = within(await screen.findByRole('dialog'))
    expect(dialog.getByText(t('bot.unlink.description', { username: 'dilnoza_bot' }))).toBeInTheDocument()
    expect(dialog.getByRole('button', { name: t('bot.unlink.submit') })).toHaveAttribute('aria-disabled', 'true')
    fireEvent.change(dialog.getByLabelText(new RegExp(t('cook.reason'))), { target: { value: ' Bot o‘chirilgan ' } })
    fireEvent.click(dialog.getByRole('button', { name: t('bot.unlink.submit') }))

    expect(await screen.findByText(t('bot.unlinked'))).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ reason: 'Bot o‘chirilgan' })
    expect(screen.getAllByText(t('bot.unlink.done')).length).toBeGreaterThan(0)
    expect(screen.getByText(t('botStatus.disabled'))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('bot.refresh') })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('bot.unlink') })).not.toBeInTheDocument()
  })

  it('a bot that works again is not taken off, and the dialog says so until it is closed', async () => {
    let status: 'token_revoked' | 'active' = 'token_revoked'
    const { calls } = mockApi(
      routes([
        {
          method: 'POST',
          path: '/api/admin/cooks/5/bot/unlink',
          respond: () => {
            // The bot's new token came after the tab was read: the tab gets it with the refusal.
            status = 'active'
            return json({ title: 'bot_active' }, 409)
          },
        },
        { path: '/api/admin/cooks/5/bot', respond: () => json({ ...cookBot, bot: { ...cookBot.bot!, status } }) },
      ]),
    )
    renderApp('/cooks/5?tab=bot', 'owner')
    const opener = await screen.findByRole('button', { name: t('bot.unlink') })
    opener.focus()
    fireEvent.click(opener)
    const dialog = within(await screen.findByRole('dialog'))
    fireEvent.change(dialog.getByLabelText(new RegExp(t('cook.reason'))), { target: { value: 'Bot o‘chirilgan' } })
    fireEvent.click(dialog.getByRole('button', { name: t('bot.unlink.submit') }))

    expect(await screen.findByText(t('botStatus.active'))).toBeInTheDocument()
    expect(calls.filter((call) => call.url === '/api/admin/cooks/5/bot')).toHaveLength(2)
    expect(within(screen.getByRole('dialog')).getByText(t('bot.unlink.active'))).toBeInTheDocument()
    fireEvent.click(within(screen.getByRole('dialog')).getAllByRole('button', { name: t('common.close') }).at(-1)!)

    // The button it was opened with is gone: the focus is on the one that is left.
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(screen.queryByRole('button', { name: t('bot.unlink') })).not.toBeInTheDocument()
    await waitFor(() => expect(screen.getByRole('button', { name: t('bot.refresh') })).toHaveFocus())
  })

  it('a bot that is taken off already is not taken off again: the dialog says so and the bot is read again', async () => {
    let status: 'token_revoked' | 'disabled' = 'token_revoked'
    mockApi(
      routes([
        {
          method: 'POST',
          path: '/api/admin/cooks/5/bot/unlink',
          respond: () => {
            // The first try went through and its answer was lost.
            status = 'disabled'
            return problem(404)
          },
        },
        { path: '/api/admin/cooks/5/bot', respond: () => json({ ...cookBot, bot: { ...cookBot.bot!, status } }) },
      ]),
    )
    renderApp('/cooks/5?tab=bot', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('bot.unlink') }))
    const dialog = within(await screen.findByRole('dialog'))
    fireEvent.change(dialog.getByLabelText(new RegExp(t('cook.reason'))), { target: { value: 'Bot o‘chirilgan' } })
    fireEvent.click(dialog.getByRole('button', { name: t('bot.unlink.submit') }))

    expect(await dialog.findByText(t('bot.unlink.already'))).toBeInTheDocument()
    expect(await screen.findByText(t('bot.unlinked'))).toBeInTheDocument()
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