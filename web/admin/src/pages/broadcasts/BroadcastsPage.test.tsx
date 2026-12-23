import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Broadcast } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { setLanguage } from '../../i18n/language.ts'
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

const draft: Broadcast = {
  id: 9,
  text: 'Qoralama matni',
  audience: 'trial',
  status: 'draft',
  recipientCount: 3,
  tested: true,
  testedAt: '2026-12-04T08:00:00Z',
  createdAt: '2026-12-04T07:00:00Z',
  startedAt: null,
  sent: 0,
  failed: 0,
  pending: 0,
}

/** The broadcast routes with a list that answers in turn (the last answer repeats). */
function routesWithList(...answers: (() => Response | Promise<Response>)[]): ApiRoute[] {
  let reads = 0
  return [
    { path: '/api/admin/broadcasts', respond: () => answers[Math.min(reads++, answers.length - 1)]() },
    { method: 'POST', path: '/api/admin/broadcasts/9/send', respond: () => json({ id: 9, recipientCount: 12 }) },
    ...routes(),
  ]
}

const textField = () => screen.findByRole('textbox', { name: new RegExp(t('broadcasts.text')) })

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

  it('needs a new test when the audience was changed and changed back: the server dropped the test at the first change', async () => {
    mockApi(routes())
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))

    for (const audience of ['trial', 'all'] as const) {
      fireEvent.click(screen.getByRole('combobox', { name: new RegExp(t('broadcasts.audience')) }))
      fireEvent.click(await screen.findByRole('option', { name: t(`broadcastAudience.${audience}`) }))
      fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))
      await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.save') })).toHaveAttribute('aria-disabled', 'true'))
    }

    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
    expect(screen.getByText(t('broadcasts.needsTest'))).toBeInTheDocument()
  })

  it('a draft that lost its test elsewhere is not "already sent": it says to test it first and closes "send"', async () => {
    const notTested = () =>
      new Response(JSON.stringify({ title: 'broadcast_not_tested', status: 409 }), {
        status: 409,
        headers: { 'Content-Type': 'application/problem+json' },
      })
    mockApi([{ method: 'POST', path: '/api/admin/broadcasts/8/send', respond: notTested }, ...routes()])
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.send') }))
    const dialog = await screen.findByRole('dialog')
    await within(dialog).findByText(t('broadcasts.confirm', { count: 5 }))
    fireEvent.click(within(dialog).getByRole('button', { name: t('broadcasts.confirmSend') }))

    expect(await screen.findByText('Matn yoki auditoriya sinovdan keyin o‘zgargan. Hech kimga yuborilmadi: avval qayta sinang.')).toBeInTheDocument()
    expect(screen.queryByText(t('broadcasts.locked'))).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
    expect(screen.getByRole('textbox', { name: new RegExp(t('broadcasts.text')) })).toHaveValue('Salom')
  })

  it('confirms with the recipient count before sending', async () => {
    const { calls } = mockApi(routes())
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.test') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.send') })).not.toHaveAttribute('aria-disabled', 'true'))

    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.send') }))
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText(t('broadcasts.confirm', { count: 5 }))).toBeInTheDocument()
    expect(calls.some((call) => call.url.endsWith('/send'))).toBe(false)
    fireEvent.click(within(dialog).getByRole('button', { name: t('broadcasts.confirmSend') }))

    await waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.url === '/api/admin/broadcasts/8/send')).toBe(true))
  })

  it('asks before a draft takes the place of a typed text that is not saved', async () => {
    mockApi(routesWithList(() => json([draft])))
    renderApp('/broadcasts', 'owner')
    fireEvent.change(await textField(), { target: { value: 'Uzoq yozilgan matn' } })

    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))
    let question = await screen.findByRole('alertdialog', { name: t('broadcasts.replaceTitle') })
    expect(await textField()).toHaveValue('Uzoq yozilgan matn')
    fireEvent.click(within(question).getByRole('button', { name: t('common.cancel') }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument())
    expect(await textField()).toHaveValue('Uzoq yozilgan matn')

    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.resume') }))
    question = await screen.findByRole('alertdialog', { name: t('broadcasts.replaceTitle') })
    fireEvent.click(within(question).getByRole('button', { name: t('broadcasts.replace') }))

    expect(await textField()).toHaveValue('Qoralama matni')
    expect(await textField()).toHaveFocus()
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('opens a draft without a question when the typed text is saved', async () => {
    mockApi(routesWithList(() => json([draft])))
    renderApp('/broadcasts', 'owner')
    await writeAndSave('Salom')

    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))

    expect(await textField()).toHaveValue('Qoralama matni')
    expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument()
  })

  it('names in the last question the cooks the send reaches now, not those of the day the draft was saved', async () => {
    let answer: (response: Response) => void = () => {}
    const slow = new Promise<Response>((resolve) => { answer = resolve })
    const today = { ...draft, recipientCount: 12 }
    const { calls } = mockApi(routesWithList(() => json([draft]), () => slow, () => json([today])))
    renderApp('/broadcasts', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))

    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.send') }))

    const question = await screen.findByRole('dialog')
    const send = within(question).getByRole('button', { name: t('broadcasts.confirmSend') })
    expect(within(question).queryByText(t('broadcasts.confirm', { count: 3 }))).not.toBeInTheDocument()
    expect(send).toHaveAttribute('aria-disabled', 'true')

    answer(json([today]))
    expect(await within(question).findByText(t('broadcasts.confirm', { count: 12 }))).toBeInTheDocument()
    expect(screen.getByText(t('broadcasts.recipients', { count: 12 }))).toBeInTheDocument()
    fireEvent.click(send)
    await waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.url === '/api/admin/broadcasts/9/send')).toBe(true))
  })

  it('does not send while the number of cooks could not be read, and reads it again on request', async () => {
    const { calls } = mockApi(
      routesWithList(() => json([draft]), () => json(null, 500), () => json([{ ...draft, recipientCount: 4 }])),
    )
    renderApp('/broadcasts', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))

    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.send') }))

    const question = await screen.findByRole('dialog')
    expect(await within(question).findByText(t('common.loadError'))).toBeInTheDocument()
    fireEvent.click(within(question).getByRole('button', { name: t('broadcasts.confirmSend') }))
    fireEvent.click(within(question).getByRole('button', { name: t('common.retry') }))
    expect(await within(question).findByText(t('broadcasts.confirm', { count: 4 }))).toBeInTheDocument()
    expect(calls.some((call) => call.url.endsWith('/send'))).toBe(false)
    expect(within(question).getByRole('button', { name: t('broadcasts.confirmSend') })).not.toHaveAttribute('aria-disabled', 'true')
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

describe('a typed text the server does not have yet', () => {
  beforeEach(() => vi.stubEnv('VITE_PLATFORM_BOT_USERNAME', 'preppa_platform_bot'))
  afterEach(() => vi.unstubAllEnvs())

  const audienceField = () => screen.getByRole('combobox', { name: new RegExp(t('broadcasts.audience')) })
  const type = async (text: string) => {
    fireEvent.change(await textField(), { target: { value: text } })
    fireEvent.click(audienceField())
    fireEvent.click(await screen.findByRole('option', { name: t('broadcastAudience.trial') }))
  }

  it('is still there when the panel is switched to another language', async () => {
    mockApi(routes())
    renderApp('/broadcasts', 'owner')
    await type('Uzoq yozilgan matn')

    act(() => setLanguage('ru'))

    expect(await screen.findByRole('heading', { level: 1, name: 'Рассылка' })).toBeInTheDocument()
    expect(await textField()).toHaveValue('Uzoq yozilgan matn')
    expect(audienceField()).toHaveTextContent(t('broadcastAudience.trial'))
    expect(screen.getByRole('button', { name: t('broadcasts.save') })).not.toHaveAttribute('aria-disabled', 'true')
  })

  it.each([
    ['the same admin', 1, 'Uzoq yozilgan matn'],
    ['another admin', 2, ''],
  ])('after the session ended at the save, for %s who signs in in this tab', async (_, userId, shown) => {
    mockApi([
      { method: 'POST', path: '/api/admin/broadcasts', respond: () => new Response(null, { status: 401 }) },
      {
        method: 'POST',
        path: '/api/auth/admin',
        respond: () => json({ token: 'next', expiresAt: new Date(Date.now() + 3_600_000).toISOString(), userId, role: 'owner' }),
      },
      ...routes(),
    ])
    renderApp('/broadcasts', 'owner')
    await type('Uzoq yozilgan matn')
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))

    expect(await screen.findByText(t('login.error.expired'))).toBeInTheDocument()
    const page = window as unknown as { preppaTelegramAuth?: (user: unknown) => void }
    await waitFor(() => expect(page.preppaTelegramAuth).toBeTypeOf('function'))
    await act(async () => page.preppaTelegramAuth!({ id: 42, first_name: 'Ada', auth_date: 1_700_000_000, hash: 'abc' }))

    expect(await textField()).toHaveValue(shown)
  })

  it('stays the edit of its draft, and is forgotten once it is saved', async () => {
    const { calls } = mockApi([
      { method: 'PUT', path: '/api/admin/broadcasts/9', respond: () => json({ id: 9, recipientCount: 3 }) },
      ...routesWithList(() => json([draft])),
    ])
    renderApp('/broadcasts', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))
    fireEvent.change(await textField(), { target: { value: 'Qoralama matni, tuzatilgan' } })

    act(() => setLanguage('ru'))
    await waitFor(async () => expect(await textField()).toHaveValue('Qoralama matni, tuzatilgan'))
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))
    await waitFor(() => expect(screen.getByRole('button', { name: t('broadcasts.save') })).toHaveAttribute('aria-disabled', 'true'))
    expect(calls.filter((call) => call.method === 'PUT').map((call) => call.body)).toEqual([{ text: 'Qoralama matni, tuzatilgan', audience: 'trial' }])
    expect(calls.some((call) => call.method === 'POST')).toBe(false)

    act(() => setLanguage('uz'))
    expect(await screen.findByRole('heading', { level: 1, name: 'Xabarnoma' })).toBeInTheDocument()
    expect(await textField()).toHaveValue('')
  })

  it('does not come back once a draft was opened instead of it', async () => {
    mockApi(routesWithList(() => json([draft])))
    renderApp('/broadcasts', 'owner')
    await type('Uzoq yozilgan matn')
    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))
    const question = await screen.findByRole('alertdialog', { name: t('broadcasts.replaceTitle') })
    fireEvent.click(within(question).getByRole('button', { name: t('broadcasts.replace') }))
    await waitFor(async () => expect(await textField()).toHaveValue('Qoralama matni'))

    act(() => setLanguage('ru'))
    expect(await screen.findByRole('heading', { level: 1, name: 'Рассылка' })).toBeInTheDocument()
    expect(await textField()).toHaveValue('')
  })
})
