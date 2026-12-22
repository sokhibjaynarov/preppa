import { fireEvent, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { t } from '../i18n/index.ts'
import { dashboard } from '../test/fixtures.ts'
import { json, mockApi, renderApp } from '../test/renderApp.tsx'

vi.mock('./audit/AuditPage.tsx', () => ({
  AuditPage: () => {
    throw new Error('broken page')
  },
}))

describe('a page that fails to render', () => {
  it('keeps the navigation, and another page works', async () => {
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    mockApi([{ path: '/api/admin/dashboard', respond: () => json(dashboard) }])
    renderApp('/audit', 'owner')

    expect(await screen.findByText(t('common.pageError'))).toBeInTheDocument()
    fireEvent.click(screen.getByRole('link', { name: t('nav.dashboard') }))

    expect(await screen.findByRole('heading', { level: 1, name: t('dashboard.title') })).toBeInTheDocument()
    expect(screen.queryByText(t('common.pageError'))).not.toBeInTheDocument()
  })
})
