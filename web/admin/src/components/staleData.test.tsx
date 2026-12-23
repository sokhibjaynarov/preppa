import { act, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it } from 'vitest'
import { createQueryClient } from '../api/queryClient.ts'
import { t } from '../i18n/index.ts'
import { cookDetail, plans } from '../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiRoute } from '../test/renderApp.tsx'

const settings = { trialDays: 14, invoiceDueDays: 7, nightlyReportTime: '21:00', defaultWorkDays: [1, 2] }

/** Renders `path`, types into a field, then fails or succeeds the background refetch. */
async function typeThenRefetch(path: string, routes: (broken: () => boolean) => ApiRoute[], field: () => Promise<HTMLElement>) {
  let broken = false
  const client = createQueryClient({ retries: 0 })
  mockApi(routes(() => broken))
  renderApp(path, 'owner', client)
  fireEvent.change(await field(), { target: { value: '33' } })

  return {
    async refetch(fail: boolean) {
      broken = fail
      await act(() => client.refetchQueries())
    },
    /** The connection is back; what is on the screen was read a while ago. */
    async online() {
      broken = false
      for (const query of client.getQueryCache().getAll()) query.setState({ dataUpdatedAt: Date.now() - 60_000 })
      await act(() => void window.dispatchEvent(new Event('online')))
    },
  }
}

const cookRoutes = (broken: () => boolean): ApiRoute[] => [
  { path: '/api/admin/cooks/5', respond: () => (broken() ? problem(500) : json(cookDetail())) },
  { path: '/api/admin/plans', respond: () => json(plans) },
]

const settingsRoutes = (broken: () => boolean): ApiRoute[] => [
  { path: '/api/admin/settings', respond: () => (broken() ? problem(500) : json(settings)) },
  { path: '/api/admin/admins', respond: () => json({ items: [] }) },
  { path: '/api/admin/invites', respond: () => json({ items: [] }) },
  { path: '/api/admin/templates', respond: () => json({ items: [] }) },
]

const cardRoutes = (broken: () => boolean): ApiRoute[] => [
  { path: '/api/admin/billing/settings', respond: () => (broken() ? problem(500) : json({ cardNumber: null, cardHolder: null })) },
]

const notes = async () =>
  within(await screen.findByRole('form', { name: t('cook.edit.title') })).getByRole('textbox', {
    name: new RegExp(t('cook.edit.notes')),
  })
const reportTime = () => screen.findByRole('textbox', { name: (name) => name.startsWith(t('platformSettings.nightlyReportTime')) })
const holder = () => screen.findByRole('textbox', { name: new RegExp(t('settings.cardHolder')) })

describe('a background refetch keeps what is typed', () => {
  afterEach(() => void window.dispatchEvent(new Event('online')))

  it.each([
    ['cook card', '/cooks/5', cookRoutes, notes],
    ['platform settings', '/settings', settingsRoutes, reportTime],
    ['payment details', '/billing?tab=rekvizitlar', cardRoutes, holder],
  ])('%s: a failed one shows a note with retry, and a good one removes it', async (_name, path, routes, field) => {
    const page = await typeThenRefetch(path, routes, field)

    await page.refetch(true)
    expect(await screen.findByText(t('common.stale'))).toBeInTheDocument()
    expect(screen.queryByText(t('common.loadError'))).not.toBeInTheDocument()
    expect(await field()).toHaveValue('33')

    await page.refetch(false)
    await waitFor(() => expect(screen.queryByText(t('common.stale'))).not.toBeInTheDocument())
    expect(await field()).toHaveValue('33')
  })

  // The browser's own word: the library's default would hold the request back and report nothing.
  it('without a connection it says so too, and back online it is read again by itself', async () => {
    const page = await typeThenRefetch('/billing?tab=rekvizitlar', cardRoutes, holder)
    act(() => void window.dispatchEvent(new Event('offline')))
    await page.refetch(true)
    expect(await screen.findByText(t('common.stale'))).toBeInTheDocument()

    await page.online()
    await waitFor(() => expect(screen.queryByText(t('common.stale'))).not.toBeInTheDocument())
    expect(await holder()).toHaveValue('33')
  })

  it('shows the error screen when there is no data at all', async () => {
    mockApi(cardRoutes(() => true))
    renderApp('/billing?tab=rekvizitlar', 'owner')

    expect(await screen.findByText(t('common.loadError'))).toBeInTheDocument()
  })
})
