import { screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { t } from './i18n/index.ts'
import { dashboard } from './test/fixtures.ts'
import { json, mockApi, renderApp } from './test/renderApp.tsx'

describe('App', () => {
  afterEach(() => {
    vi.unstubAllEnvs()
  })

  it('renders the dashboard heading inside the main landmark', async () => {
    mockApi([{ path: '/api/admin/dashboard', respond: () => json(dashboard) }])
    renderApp('/')

    const heading = await screen.findByRole('heading', { level: 1, name: t('dashboard.title') })
    expect(screen.getByRole('main')).toContainElement(heading)
  })

  it('shows a not-found view for an unknown route', async () => {
    mockApi([])
    renderApp('/no-such-page')

    expect(await screen.findByRole('heading', { level: 1, name: t('notFound.title') })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: t('notFound.home') })).toHaveAttribute('href', '/')
  })
})
