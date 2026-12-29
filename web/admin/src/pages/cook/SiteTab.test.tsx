import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookSite, CookSiteUpdate } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookDetail, cookSite, plans } from '../../test/fixtures.ts'
import { json, mockApi, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

function routes(site: () => CookSite, put?: (body: CookSiteUpdate) => Response): ApiRoute[] {
  return [
    ...(put ? [{ method: 'PUT', path: '/api/admin/cooks/5/site', respond: (call: { body?: unknown }) => put(call.body as CookSiteUpdate) } as ApiRoute] : []),
    { path: '/api/admin/cooks/5', respond: () => json(cookDetail()) },
    { path: '/api/admin/cooks/5/site', respond: () => json(site()) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

const panel = async () => within(await screen.findByRole('tabpanel', { name: t('cook.tab.sayt') }))
const dialog = async () => within(await screen.findByRole('dialog'))
const giveReason = (inside: ReturnType<typeof within>, reason: string) =>
  fireEvent.change(inside.getByLabelText(new RegExp(t('cook.reason'))), { target: { value: reason } })

describe('cook card "Sayt"', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('support sees the address, the state and the 30 days from a visit to an order, and changes nothing', async () => {
    mockApi(routes(() => cookSite))
    renderApp('/cooks/5?tab=sayt', 'support')

    const tab = await panel()
    expect(await tab.findByRole('link', { name: /dilnoza\.preppa\.uz/ })).toHaveAttribute('href', 'https://dilnoza.preppa.uz')
    expect(tab.getByText(t('site.status.on'))).toBeInTheDocument()
    expect(tab.getByText('dilnoza-osh')).toBeInTheDocument()
    const funnel = within(tab.getByRole('region', { name: t('site.funnel') }))
    expect(funnel.getAllByText(/^[\d\s]+$/).map((number) => number.textContent!.replace(/\s/g, ''))).toEqual(['1240', '85', '61', '47'])
    for (const name of [t('site.rename'), t('site.turnOff'), t('site.turnOn')]) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument()
    }
  })

  it('owner turns the site off with a reason', async () => {
    let site = cookSite
    const { calls } = mockApi(routes(() => site, (body) => json((site = { ...site, enabled: body.enabled }))))
    renderApp('/cooks/5?tab=sayt', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('site.turnOff') }))
    const inside = await dialog()
    expect(inside.getByText(t('site.turnOff.description', { address: 'dilnoza.preppa.uz' }))).toBeInTheDocument()
    expect(inside.getByRole('button', { name: t('site.turnOff') })).toHaveAttribute('aria-disabled', 'true')
    giveReason(inside, ' Birovning brendi ')
    fireEvent.click(inside.getByRole('button', { name: t('site.turnOff') }))

    expect(await screen.findByRole('button', { name: t('site.turnOn') })).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      slug: 'dilnoza', enabled: false, reason: 'Birovning brendi', expectedSlug: 'dilnoza', expectedEnabled: true,
    })
    // A site that is off opens nowhere: its address is no link.
    expect(screen.queryByRole('link', { name: /dilnoza\.preppa\.uz/ })).not.toBeInTheDocument()
  })

  it('owner gives another name; one that is taken is said in the dialog', async () => {
    let site = cookSite
    const { calls } = mockApi(
      routes(
        () => site,
        (body) => (body.slug === 'aziza' ? json({ title: 'slug_taken' }, 409) : json((site = { ...site, slug: body.slug }))),
      ),
    )
    renderApp('/cooks/5?tab=sayt', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('site.rename') }))
    const inside = await dialog()
    const field = inside.getByLabelText(new RegExp(t('site.name')))
    const submit = inside.getByRole('button', { name: t('site.rename') })
    giveReason(inside, 'Oshpaz so‘radi')
    // The name it has, and one that cannot be: nothing to send.
    expect(submit).toHaveAttribute('aria-disabled', 'true')
    fireEvent.change(field, { target: { value: 'a--b' } })
    expect(submit).toHaveAttribute('aria-disabled', 'true')

    fireEvent.change(field, { target: { value: 'Aziza' } })
    fireEvent.click(submit)
    expect(await inside.findByText(t('site.error.taken'))).toBeInTheDocument()

    fireEvent.change(field, { target: { value: 'aziza-2' } })
    fireEvent.click(submit)
    expect(await screen.findByRole('link', { name: /aziza-2\.preppa\.uz/ })).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'PUT').map((call) => (call.body as CookSiteUpdate).slug)).toEqual(['aziza', 'aziza-2'])
  })

  it('a site the cook changed meanwhile is not written over: the dialog says so, and the tab shows it as it is', async () => {
    let site = cookSite
    mockApi(
      routes(
        () => site,
        () => {
          site = { ...cookSite, enabled: false }
          return json({ title: 'site_changed' }, 409)
        },
      ),
    )
    renderApp('/cooks/5?tab=sayt', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('site.turnOff') }))
    const inside = await dialog()
    giveReason(inside, 'Birovning brendi')
    fireEvent.click(inside.getByRole('button', { name: t('site.turnOff') }))

    expect(await inside.findByText(t('site.error.changed'))).toBeInTheDocument()
    await waitFor(() => expect(screen.getByText(t('site.status.off'))).toBeInTheDocument())
  })

  it('a cook without a site: the owner opens one under the suggested name', async () => {
    let site: CookSite = { ...cookSite, slug: null, suggestion: 'dilnoza-opa', url: null, enabled: false, about: null, instagram: null, updatedAt: null, oldSlugs: [] }
    const { calls } = mockApi(routes(() => site, (body) => json((site = { ...cookSite, slug: body.slug }))))
    renderApp('/cooks/5?tab=sayt', 'owner')
    fireEvent.click(await screen.findByRole('button', { name: t('site.create') }))
    const inside = await dialog()
    giveReason(inside, 'Oshpaz so‘radi')
    fireEvent.click(inside.getByRole('button', { name: t('site.create') }))

    expect(await screen.findByRole('link', { name: /dilnoza-opa\.preppa\.uz/ })).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ slug: 'dilnoza-opa', enabled: true, expectedSlug: null, expectedEnabled: false })
  })

  it('a server without sites says so', async () => {
    mockApi(routes(() => ({ ...cookSite, hostSuffix: null, slug: null, url: null, enabled: false })))
    renderApp('/cooks/5?tab=sayt', 'owner')
    expect(await screen.findByText(t('site.off.server'))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('site.create') })).not.toBeInTheDocument()
  })
})
