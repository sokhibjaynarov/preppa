import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { Broadcast, MessageTemplate } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import { plans } from '../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../test/renderApp.tsx'

/** The connection goes right after the save: the list that the form opens from is asked for again and never answers. */
function listLostAfter(path: string, list: unknown, ...saves: ApiRoute[]): ApiRoute[] {
  let isSaved = false
  return [
    { path, respond: () => (isSaved ? new Promise<Response>(() => {}) : json(list)) },
    ...saves.map((save) => ({
      ...save,
      respond: (call: Parameters<ApiRoute['respond']>[0]) => {
        isSaved = true
        return save.respond(call)
      },
    })),
  ]
}

const field = (label: string) => ({ name: new RegExp(label) })

describe('a form opened again right after its save shows what was saved', () => {
  it('plan', async () => {
    const { calls } = mockApi(
      listLostAfter('/api/admin/plans', plans, {
        method: 'PUT',
        path: '/api/admin/plans/2',
        respond: ({ body }) => json({ ...plans[1]!, ...(body as object) }),
      }),
    )
    renderApp('/billing?tab=tariflar', 'owner')
    async function change(label: string, value: string) {
      fireEvent.click((await screen.findAllByRole('button', { name: t('plans.edit') }))[1]!)
      const dialog = within(await screen.findByRole('form', { name: t('plan.dialog.edit') }))
      fireEvent.change(dialog.getByRole('textbox', field(label)), { target: { value } })
      fireEvent.click(dialog.getByRole('button', { name: t('plan.save') }))
      await waitFor(() => expect(screen.queryByRole('form', { name: t('plan.dialog.edit') })).not.toBeInTheDocument())
    }

    await change(t('plan.field.monthly'), '250000')
    await change(t('plan.field.perOrder'), '700')

    // The next invoices go out at the new price: the second save did not bring the old one back.
    expect(calls.filter((call) => call.method === 'PUT').at(-1)?.body).toMatchObject({ monthlyPrice: 250_000, perOrderPrice: 700 })
  })

  it('bot text, saved and then set back to the standard one', async () => {
    const standard: MessageTemplate = { key: 'bot.welcome', lang: 'uz', text: 'Salom {name}', defaultText: 'Salom {name}', isDefault: true }
    mockApi(
      listLostAfter(
        '/api/admin/templates',
        { items: [standard] },
        {
          method: 'PUT',
          path: '/api/admin/templates',
          respond: ({ body }) => json({ ...standard, ...(body as object), isDefault: false }),
        },
        { method: 'POST', path: '/api/admin/templates/reset', respond: () => json(standard) },
      ),
    )
    renderApp('/settings', 'owner')
    async function open() {
      fireEvent.click(await screen.findByRole('button', { name: t('templates.edit') }))
      return within(await screen.findByRole('dialog'))
    }
    const closed = () => waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())

    let dialog = await open()
    fireEvent.change(dialog.getByRole('textbox', field(t('templates.text'))), { target: { value: 'Assalomu alaykum, {name}' } })
    fireEvent.click(dialog.getByRole('button', { name: t('templates.save') }))
    await closed()

    dialog = await open()
    expect(dialog.getByRole('textbox', field(t('templates.text')))).toHaveValue('Assalomu alaykum, {name}')
    fireEvent.click(dialog.getByRole('button', { name: t('templates.reset') }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: t('templates.resetAction') }))
    await closed()

    dialog = await open()
    expect(dialog.getByRole('textbox', field(t('templates.text')))).toHaveValue('Salom {name}')
    expect(dialog.queryByRole('button', { name: t('templates.reset') })).not.toBeInTheDocument()
  })

  it('broadcast draft', async () => {
    const draft: Broadcast = {
      id: 9, text: 'Qoralama matni', audience: 'trial', status: 'draft', recipientCount: 3, tested: true,
      testedAt: '2026-12-04T08:00:00Z', createdAt: '2026-12-04T07:00:00Z', startedAt: null, sent: 0, failed: 0, pending: 0,
    }
    mockApi(
      listLostAfter('/api/admin/broadcasts', [draft], {
        method: 'PUT',
        path: '/api/admin/broadcasts/9',
        respond: () => json({ id: 9, recipientCount: 4 }),
      }),
    )
    renderApp('/broadcasts', 'owner')
    const text = () => screen.getByRole('textbox', field(t('broadcasts.text')))

    fireEvent.click(await screen.findByRole('button', { name: t('broadcasts.resume') }))
    fireEvent.change(text(), { target: { value: 'Yangi matn' } })
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.save') }))
    await screen.findByText(t('broadcasts.saved'))
    fireEvent.click(screen.getByRole('button', { name: t('broadcasts.resume') }))

    expect(text()).toHaveValue('Yangi matn')
    expect(screen.getByText(t('broadcasts.recipients', { count: 4 }))).toBeInTheDocument()
    // Another text than the one that was tested.
    expect(screen.getByRole('button', { name: t('broadcasts.send') })).toHaveAttribute('aria-disabled', 'true')
  })
})
