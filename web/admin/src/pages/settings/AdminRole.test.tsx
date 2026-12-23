import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import type { AdminUser } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

const person = (id: number, role: AdminUser['role'], name: string): AdminUser => ({
  id,
  role,
  name,
  username: null,
  isSelf: false,
  createdAt: '2026-12-01T08:00:00Z',
})

const routes: ApiRoute[] = [
  { path: '/api/admin/settings', respond: () => json({ trialDays: 14, invoiceDueDays: 7, nightlyReportTime: '21:00', defaultWorkDays: [1] }) },
  { path: '/api/admin/admins', respond: () => json({ items: [person(2, 'support', 'Malika'), person(3, 'owner', 'Jasur')] }) },
  { path: '/api/admin/invites', respond: () => json({ items: [] }) },
  { path: '/api/admin/templates', respond: () => json({ items: [] }) },
  { method: 'PUT', path: /\/api\/admin\/admins\/\d+/, respond: () => new Response(null, { status: 204 }) },
]

describe('admin role change', () => {
  it.each([
    ['adminUsers.makeOwner', 'adminUsers.makeOwnerConfirm', 'Malika', { role: 'owner' }],
    ['adminUsers.makeSupport', 'adminUsers.makeSupportConfirm', 'Jasur', { role: 'support' }],
  ] as const)('%s asks first, names the person and saves only on confirm', async (button, description, name, body) => {
    const { calls } = mockApi(routes)
    renderApp('/settings', 'owner')

    fireEvent.click(await screen.findByRole('button', { name: t(button) }))
    let dialog = await screen.findByRole('alertdialog')
    expect(within(dialog).getByText(t(description, { name }))).toBeInTheDocument()
    fireEvent.click(within(dialog).getByRole('button', { name: t('common.cancel') }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).not.toBeInTheDocument())
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)

    fireEvent.click(screen.getByRole('button', { name: t(button) }))
    dialog = await screen.findByRole('alertdialog')
    fireEvent.click(within(dialog).getByRole('button', { name: t(button) }))

    await waitFor(() => expect(calls.find((call) => call.method === 'PUT')?.body).toEqual(body))
  })
})
