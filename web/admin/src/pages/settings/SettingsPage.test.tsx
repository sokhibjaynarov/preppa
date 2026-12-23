import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { AdminUser, MessageTemplate, PlatformSettings } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { dashboard } from '../../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

const settings: PlatformSettings = {
  trialDays: 14,
  invoiceDueDays: 7,
  nightlyReportTime: '21:00',
  defaultWorkDays: [1, 2, 3, 4, 5],
}

const admins: AdminUser[] = [
  { id: 1, name: 'Sokhib', username: 'sokhib', role: 'owner', createdAt: '2026-12-01T05:00:00Z', isSelf: true },
  { id: 2, name: 'Dilnoza', username: null, role: 'support', createdAt: '2026-12-02T05:00:00Z', isSelf: false },
]

const templates: MessageTemplate[] = [{ key: 'bot.welcome', lang: 'uz', text: 'Salom {name}' }]

function routes(extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: '/api/admin/dashboard', respond: () => json(dashboard) },
    { path: '/api/admin/settings', respond: () => json(settings) },
    { path: '/api/admin/admins', respond: () => json({ items: admins }) },
    { path: '/api/admin/templates', respond: () => json({ items: templates }) },
  ]
}

describe('Settings page', () => {
  it('validates the trial length before it saves', async () => {
    const { calls } = mockApi(routes())
    renderApp('/settings', 'owner')

    const form = await screen.findByRole('form', { name: t('platformSettings.title') })
    const trial = within(form).getByLabelText(new RegExp(t('platformSettings.trialDays').split(',')[0]))
    fireEvent.change(trial, { target: { value: '91' } })
    fireEvent.blur(trial)
    fireEvent.click(within(form).getByRole('button', { name: t('platformSettings.save') }))

    expect(await within(form).findByText(t('platformSettings.trialDaysRange'))).toBeInTheDocument()
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)
  })

  it('saves the settings', async () => {
    const { calls } = mockApi(
      routes([{ method: 'PUT', path: '/api/admin/settings', respond: () => json({ ...settings, trialDays: 30 }) }]),
    )
    renderApp('/settings', 'owner')

    const form = await screen.findByRole('form', { name: t('platformSettings.title') })
    const trial = within(form).getByLabelText(new RegExp(t('platformSettings.trialDays').split(',')[0]))
    fireEvent.change(trial, { target: { value: '30' } })
    fireEvent.blur(trial)
    fireEvent.click(within(form).getByRole('button', { name: t('platformSettings.save') }))

    await waitFor(() => expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({ ...settings, trialDays: 30 }))
  })

  it('hides role change and removal on your own row', async () => {
    mockApi(routes())
    renderApp('/settings', 'owner')

    const table = await screen.findByRole('table', { name: t('adminUsers.table') })
    const other = (await within(table).findByText('Dilnoza')).closest('tr') as HTMLElement
    const self = (await within(table).findByText(/Sokhib/)).closest('tr') as HTMLElement
    expect(within(other).getByRole('button', { name: t('adminUsers.remove') })).toBeInTheDocument()
    expect(within(other).getByRole('button', { name: t('adminUsers.makeOwner') })).toBeInTheDocument()
    expect(within(self).queryByRole('button', { name: t('adminUsers.remove') })).not.toBeInTheDocument()
    expect(within(self).queryByRole('button', { name: t('adminUsers.makeSupport') })).not.toBeInTheDocument()
  })

  it('shows the server message when a template edit is refused', async () => {
    mockApi(
      routes([
        {
          method: 'PUT',
          path: '/api/admin/templates',
          respond: () => problem(400, { text: ['Keep exactly these placeholders: {name}.'] }),
        },
      ]),
    )
    renderApp('/settings', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t('templates.edit') }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByRole('textbox', { name: new RegExp(t('templates.text')) }), { target: { value: 'Salom' } })
    fireEvent.click(within(dialog).getByRole('button', { name: t('templates.save') }))

    expect(await within(dialog).findByText(t('common.serverRejected', { detail: 'Keep exactly these placeholders: {name}.' }))).toBeInTheDocument()
  })

  it('warns that bot profile texts reach only newly set-up bots, and not for message texts', async () => {
    templates.push({ key: 'cmd.start', lang: 'uz', text: 'Boshlash' })
    try {
      mockApi(routes())
      renderApp('/settings', 'owner')

      const buttons = await screen.findAllByRole('button', { name: t('templates.edit') })
      expect(buttons).toHaveLength(2)
      fireEvent.click(buttons[1])
      expect(await within(await screen.findByRole('dialog')).findByText(t('templates.newBotsOnly'))).toBeInTheDocument()
      fireEvent.click(within(screen.getByRole('dialog')).getAllByRole('button', { name: t('common.close') }).at(-1)!)
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

      fireEvent.click(screen.getAllByRole('button', { name: t('templates.edit') })[0])
      const dialog = await screen.findByRole('dialog')
      expect(within(dialog).getByRole('textbox', { name: new RegExp(t('templates.text')) })).toBeInTheDocument()
      expect(within(dialog).queryByText(t('templates.newBotsOnly'))).not.toBeInTheDocument()
    } finally {
      templates.pop()
    }
  })

  it('has an English segment: it asks for lang=en and notes that Telegram profiles stay uz and ru', async () => {
    const english: MessageTemplate[] = [{ key: 'cmd.start', lang: 'en', text: 'Start' }]
    const { calls } = mockApi([
      { path: /^\/api\/admin\/templates\?.*lang=en/, respond: () => json({ items: english }) },
      ...routes(),
    ])
    renderApp('/settings', 'owner')

    await screen.findAllByRole('button', { name: t('templates.edit') })
    expect(screen.queryByText(t('templates.enProfileNote'))).not.toBeInTheDocument()
    for (const name of ['O‘zbekcha', 'Русский']) expect(screen.getByRole('radio', { name })).toBeInTheDocument()
    fireEvent.click(screen.getByRole('radio', { name: 'English' }))

    expect(await screen.findByText(t('templates.enProfileNote'))).toBeInTheDocument()
    await waitFor(() => expect(calls.some((call) => call.url.includes('lang=en'))).toBe(true))
    fireEvent.click(await screen.findByRole('button', { name: t('templates.edit') }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).getByText(t('templates.enProfileNote'))).toBeInTheDocument()
  })

  describe('reset to standard', () => {
    const edited: MessageTemplate = { key: 'bot.welcome', lang: 'uz', text: 'Salom {name}!', defaultText: 'Salom {name}', isDefault: false }
    const standard: MessageTemplate = { key: 'cmd.start', lang: 'uz', text: 'Boshlash', defaultText: 'Boshlash', isDefault: true }
    const list = [edited, standard]
    const listRoute = { path: '/api/admin/templates', respond: () => json({ items: list }) }

    it('marks only edited rows', async () => {
      mockApi([listRoute, ...routes().slice(1)])
      renderApp('/settings', 'owner')

      const table = await screen.findByRole('table', { name: t('templates.table') })
      const editedRow = (await within(table).findByText('bot.welcome')).closest('tr') as HTMLElement
      const standardRow = within(table).getByText('cmd.start').closest('tr') as HTMLElement
      const mark = within(editedRow).getByText(t('templates.edited'))
      // Plain supporting text, not a Badge: in the admin a Badge is for counts only (web/admin/CLAUDE.md).
      expect(mark.closest('.astryx-badge')).toBeNull()
      expect(within(standardRow).queryByText(t('templates.edited'))).not.toBeInTheDocument()
    })

    it('offers the reset only for an edited text', async () => {
      mockApi([listRoute, ...routes().slice(1)])
      renderApp('/settings', 'owner')

      const buttons = await screen.findAllByRole('button', { name: t('templates.edit') })
      fireEvent.click(buttons[1])
      const plain = await screen.findByRole('dialog')
      expect(within(plain).queryByRole('button', { name: t('templates.reset') })).not.toBeInTheDocument()
      fireEvent.click(within(plain).getAllByRole('button', { name: t('common.close') }).at(-1)!)
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

      fireEvent.click(screen.getAllByRole('button', { name: t('templates.edit') })[0])
      expect(within(await screen.findByRole('dialog')).getByRole('button', { name: t('templates.reset') })).toBeInTheDocument()
    })

    it('confirms with the standard text, then posts key and lang', async () => {
      const { calls } = mockApi([
        listRoute,
        { method: 'POST', path: '/api/admin/templates/reset', respond: () => json({ ...edited, text: edited.defaultText, isDefault: true }) },
        ...routes().slice(1),
      ])
      renderApp('/settings', 'owner')

      fireEvent.click((await screen.findAllByRole('button', { name: t('templates.edit') }))[0])
      fireEvent.click(within(await screen.findByRole('dialog')).getByRole('button', { name: t('templates.reset') }))
      const confirm = await screen.findByRole('alertdialog')
      expect(within(confirm).getByText(/Salom \{name\}$/)).toBeInTheDocument()
      expect(calls.some((call) => call.method === 'POST')).toBe(false)
      fireEvent.click(within(confirm).getByRole('button', { name: t('templates.resetAction') }))

      await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ key: 'bot.welcome', lang: 'uz' }))
      await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    })
  })

  it('gives support no navigation item and a refusal page', async () => {
    mockApi(routes())
    renderApp('/settings', 'support')

    expect(await screen.findByText(t('settingsPage.forbidden'))).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: t('nav.settings') })).not.toBeInTheDocument()
  })

  it('gives the owner a navigation item', async () => {
    mockApi(routes())
    renderApp('/', 'owner')

    expect(await screen.findByRole('link', { name: t('nav.settings') })).toBeInTheDocument()
  })
})
