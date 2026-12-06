import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { Broadcast } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { dashboard } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

const history: Broadcast[] = [
  {
    id: 7,
    text: 'Yangi tarif haqida',
    audience: 'debtor',
    status: 'sent',
    recipientCount: 12,
    tested: true,
    testedAt: '2026-12-04T08:00:00Z',
    createdAt: '2026-12-04T07:00:00Z',
    startedAt: '2026-12-04T08:05:00Z',
    sent: 10,
    failed: 2,
    pending: 0,
  },
]

function routes(): ApiRoute[] {
  return [
    { path: '/api/admin/dashboard', respond: () => json(dashboard) },
    { path: '/api/admin/broadcasts', respond: () => json(history) },
    { method: 'POST', path: '/api/admin/broadcasts', respond: () => json({ id: 8, recipientCount: 5 }) },
    { method: 'PUT', path: '/api/admin/broadcasts/8', respond: () => json({ id: 8, recipientCount: 5 }) },
    { method: 'POST', path: '/api/admin/broadcasts/8/test', respond: () => new Response(null, { status: 204 }) },
    { method: 'POST', path: '/api/admin/broadcasts/8/send', respond: () => json({ id: 8, recipientCount: 5 }) },
  ]
}

async function writeAndSave(text: string) {
  fireEvent.change(await screen.findByRole('textbox', { name: new RegExp(t('broadcasts.text')) }), { target: { value: text } })
  fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))
  await screen.findByText(t('broadcasts.recipients', { count: 5 }))
}

describe('Broadcasts page', () => {
  it('keeps "send" disabled until the saved text was tested', async () => {
    const { calls } = mockApi(routes())
    renderApp('/broadcasts', 'owner')

    await writeAndSave('Salom')
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
    expect(calls.find((call) => call.method === 'POST' && call.url === '/api/admin/broadcasts')?.body).toEqual({
      text: 'Salom',
      audience: 'all',
    })

    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))

    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))
    expect(calls.some((call) => call.method === 'POST' && call.url === '/api/admin/broadcasts/8/test')).toBe(true)
  })

  it('disables "send" again when the text is edited after the test', async () => {
    mockApi(routes())
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))

    fireEvent.change(screen.getByRole('textbox', { name: new RegExp(t('broadcasts.text')) }), { target: { value: 'Salom!' } })

    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
  })

  it('disables "send" again when the audience is changed and saved after the test', async () => {
    mockApi(routes())
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))

    fireEvent.click(screen.getByRole('combobox', { name: new RegExp(t('broadcasts.audience')) }))
    fireEvent.click(await screen.findByRole('option', { name: t('broadcastAudience.trial') }))
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))

    // Saved with the new audience, but not tested with it: the server cleared its test mark too.
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.save') })).toHaveAttribute('aria-disabled', 'true'))
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
  })

  it('confirms with the recipient count before sending', async () => {
    const { calls } = mockApi(routes())
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))

    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.send') }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(t('broadcasts.confirm', { count: 5 }))).toBeInTheDocument()
    expect(calls.some((call) => call.url.endsWith('/send'))).toBe(false)
    fireEvent.click(within(dialog).getByRole('button', { name: t('broadcasts.confirmSend') }))

    await waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.url === '/api/admin/broadcasts/8/send')).toBe(true))
  })

  it('shows the history with sent, failed and pending counts', async () => {
    mockApi(routes())
    renderApp('/broadcasts', 'owner')

    const table = await screen.findByRole('table', { name: t('broadcasts.table') })
    expect(within(table).getByText('Yangi tarif haqida')).toBeInTheDocument()
    expect(within(table).getByText(t('broadcastStatus.sent'))).toBeInTheDocument()
    expect(within(table).getByText(t('broadcastAudience.debtor'))).toBeInTheDocument()
    expect(within(table).getByText('10')).toBeInTheDocument()
    expect(within(table).getByText('2')).toBeInTheDocument()
  })

  it('has no menu item for support, whose route shows the 403 screen', async () => {
    const { calls } = mockApi(routes())
    renderApp('/broadcasts', 'support')

    expect(await screen.findByRole('heading', { name: t('broadcasts.forbidden') })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t('nav.broadcasts') })).not.toBeInTheDocument()
    expect(calls.some((call) => call.url.startsWith('/api/admin/broadcasts'))).toBe(false)
  })

  it('gives the owner the menu item', async () => {
    mockApi(routes())
    renderApp('/', 'owner')

    expect(await screen.findByRole('link', { name: t('nav.broadcasts') })).toBeInTheDocument()
  })
})
