import { fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookDetail } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { activity, cookDetail, plans } from '../../test/fixtures.ts'
import { json, mockApi, problem, renderApp, type ApiRoute } from '../../test/renderApp.tsx'

function routes(detail: CookDetail = cookDetail(), extra: ApiRoute[] = []): ApiRoute[] {
  return [
    ...extra,
    { path: `/api/admin/cooks/${detail.id}`, respond: () => json(detail) },
    { path: `/api/admin/cooks/${detail.id}/activity`, respond: () => json(activity) },
    { path: '/api/admin/plans', respond: () => json(plans) },
  ]
}

const IMPERSONATION = '/api/admin/cooks/5/impersonation'

async function openCard(role: 'owner' | 'support', detail?: CookDetail, extra?: ApiRoute[]) {
  const api = mockApi(routes(detail, extra))
  renderApp('/cooks/5', role)
  await screen.findByRole('heading', { level: 1, name: 'Dilnoza opa' })
  return api
}

function type(label: string, value: string) {
  fireEvent.change(screen.getByLabelText(new RegExp(label)), { target: { value } })
}

describe('cook card actions', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('support sees the impersonation and Telegram buttons but no block button or mode choice', async () => {
    await openCard('support')

    expect(screen.queryByRole('button', { name: t('cook.block') })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: t('cook.unblock') })).not.toBeInTheDocument()
    expect(screen.getByRole('link', { name: t('cook.telegramWrite') })).toHaveAttribute('href', 'https://t.me/dilnoza')

    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate') }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).queryByText(t('cook.impersonate.write'))).not.toBeInTheDocument()
    expect(within(dialog).queryByText(t('cook.impersonate.view'))).not.toBeInTheDocument()
  })

  it('does not submit the impersonation without a reason', async () => {
    const { calls } = await openCard('owner')
    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate') }))
    const dialog = await screen.findByRole('dialog')
    const submit = within(dialog).getByRole('button', { name: t('cook.impersonate.submit') })

    expect(submit).toHaveAttribute('aria-disabled', 'true')
    fireEvent.click(submit)
    type(t('cook.reason'), ' ab ')
    expect(submit).toHaveAttribute('aria-disabled', 'true')
    fireEvent.submit(dialog.querySelector('form')!)

    expect(calls.some((call) => call.url === IMPERSONATION)).toBe(false)
  })

  it('opens the tab inside the click, then points it at the returned URL (view only for support)', async () => {
    const tab = { opener: {} as unknown, close: vi.fn(), location: { href: '' } }
    const open = vi.fn(() => tab)
    vi.stubGlobal('open', open)
    const { calls } = await openCard('support', undefined, [
      { method: 'POST', path: IMPERSONATION, respond: () => json({ url: 'https://app.test/#imp=abc', expiresAt: '2026-12-05T10:00:00Z' }) },
    ])
    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate') }))
    await screen.findByRole('dialog')
    type(t('cook.reason'), 'Shikoyatni tekshirish')

    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate.submit') }))

    // Opened synchronously in the click, before the request resolves.
    expect(open).toHaveBeenCalledWith('about:blank', '_blank')
    await waitFor(() => expect(tab.location.href).toBe('https://app.test/#imp=abc'))
    expect(calls.find((call) => call.url === IMPERSONATION)?.body).toEqual({ reason: 'Shikoyatni tekshirish', write: false })
    expect(tab.close).not.toHaveBeenCalled()
  })

  it('closes the blank tab and shows an error when the session cannot start', async () => {
    const tab = { opener: {} as unknown, close: vi.fn(), location: { href: '' } }
    vi.stubGlobal('open', vi.fn(() => tab))
    await openCard('owner', undefined, [{ method: 'POST', path: IMPERSONATION, respond: () => problem(503) }])
    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate') }))
    await screen.findByRole('dialog')
    type(t('cook.reason'), 'Shikoyatni tekshirish')

    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate.submit') }))

    expect(await screen.findByText(t('cook.impersonate.unavailable'))).toBeInTheDocument()
    expect(tab.close).toHaveBeenCalled()
  })

  it('requires the confirmation tick before the owner starts a writing session', async () => {
    vi.stubGlobal('open', vi.fn(() => ({ opener: null, close: vi.fn(), location: { href: '' } })))
    const { calls } = await openCard('owner', undefined, [
      { method: 'POST', path: IMPERSONATION, respond: () => json({ url: 'https://app.test/#imp=abc', expiresAt: '2026-12-05T10:00:00Z' }) },
    ])
    fireEvent.click(screen.getByRole('button', { name: t('cook.impersonate') }))
    const dialog = await screen.findByRole('dialog')
    type(t('cook.reason'), 'Menyuni tuzatish')
    expect(within(dialog).queryByText(t('cook.impersonate.warning'))).not.toBeInTheDocument()

    fireEvent.click(within(dialog).getByRole('radio', { name: t('cook.impersonate.write') }))

    expect(within(dialog).getByText(t('cook.impersonate.warning'))).toBeInTheDocument()
    const submit = within(dialog).getByRole('button', { name: t('cook.impersonate.submit') })
    expect(submit).toHaveAttribute('aria-disabled', 'true')
    fireEvent.submit(dialog.querySelector('form')!)
    expect(calls.some((call) => call.url === IMPERSONATION)).toBe(false)

    fireEvent.click(within(dialog).getByRole('checkbox', { name: t('cook.impersonate.confirm') }))
    expect(submit).not.toHaveAttribute('aria-disabled', 'true')
    fireEvent.click(submit)

    await waitFor(() => expect(calls.find((call) => call.url === IMPERSONATION)?.body).toEqual({ reason: 'Menyuni tuzatish', write: true }))
  })

  it('blocks with a reason and shows the unblock button once the cook is suspended', async () => {
    let current = cookDetail()
    const { calls } = await openCard('owner', undefined, [
      { path: '/api/admin/cooks/5', respond: () => json(current) },
      {
        method: 'POST',
        path: '/api/admin/cooks/5/block',
        respond: () => json((current = cookDetail({ status: 'suspended' }))),
      },
    ])
    fireEvent.click(screen.getByRole('button', { name: t('cook.block') }))
    const dialog = await screen.findByRole('dialog')
    const submit = within(dialog).getByRole('button', { name: t('cook.block.submit') })
    expect(submit).toHaveAttribute('aria-disabled', 'true')

    type(t('cook.reason'), ' To‘lov muammosi ')
    fireEvent.click(submit)

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument())
    expect(calls.find((call) => call.url === '/api/admin/cooks/5/block')?.body).toEqual({ reason: 'To‘lov muammosi' })
    expect(await screen.findByRole('button', { name: t('cook.unblock') })).toBeInTheDocument()
  })

  it('unblocks a suspended cook with a reason', async () => {
    let current = cookDetail({ status: 'suspended' })
    const { calls } = await openCard('owner', current, [
      { path: '/api/admin/cooks/5', respond: () => json(current) },
      { method: 'POST', path: '/api/admin/cooks/5/unblock', respond: () => json((current = cookDetail())) },
    ])
    fireEvent.click(screen.getByRole('button', { name: t('cook.unblock') }))
    const dialog = await screen.findByRole('dialog')
    type(t('cook.reason'), 'Qarz to‘landi')

    fireEvent.click(within(dialog).getByRole('button', { name: t('cook.unblock.submit') }))

    await waitFor(() => expect(calls.find((call) => call.url === '/api/admin/cooks/5/unblock')?.body).toEqual({ reason: 'Qarz to‘landi' }))
    expect(await screen.findByRole('button', { name: t('cook.block') })).toBeInTheDocument()
  })

  it.each([
    ['block', 'unblock', 'active', 'suspended', 'The cook is already blocked.'],
    ['unblock', 'block', 'suspended', 'active', 'The cook is not blocked.'],
  ] as const)('"%s" that is done already is not blamed on the reason, and the card is read again', async (mode, opposite, before, done, refusal) => {
    let current = cookDetail({ status: before })
    await openCard('owner', current, [
      { path: '/api/admin/cooks/5', respond: () => json(current) },
      {
        method: 'POST',
        path: `/api/admin/cooks/5/${mode}`,
        respond: () => {
          // Another owner did it after this card was read.
          current = cookDetail({ status: done })
          return problem(400, { status: [refusal] })
        },
      },
    ])
    fireEvent.click(screen.getByRole('button', { name: t(`cook.${mode}`) }))
    const dialog = within(await screen.findByRole('dialog'))
    type(t('cook.reason'), 'Mijozlar shikoyati')
    fireEvent.click(dialog.getByRole('button', { name: t(`cook.${mode}.submit`) }))

    expect(await dialog.findByText(t(`cook.${mode}.already`))).toBeInTheDocument()
    expect(dialog.queryByText(t('cook.reason.invalid'))).not.toBeInTheDocument()
    expect(await screen.findByRole('button', { name: t(`cook.${opposite}`) })).toBeInTheDocument()
  })

  it('a block whose answer was lost says that it is done once the card is read again', async () => {
    let current = cookDetail()
    await openCard('owner', current, [
      { path: '/api/admin/cooks/5', respond: () => json(current) },
      {
        method: 'POST',
        path: '/api/admin/cooks/5/block',
        respond: () => {
          current = cookDetail({ status: 'suspended' })
          throw new TypeError('Failed to fetch')
        },
      },
    ])
    fireEvent.click(screen.getByRole('button', { name: t('cook.block') }))
    const dialog = within(await screen.findByRole('dialog'))
    type(t('cook.reason'), 'Mijozlar shikoyati')
    fireEvent.click(dialog.getByRole('button', { name: t('cook.block.submit') }))

    expect(await dialog.findByText(t('cook.block.already'))).toBeInTheDocument()
    expect(dialog.queryByText(t('cook.action.failed'))).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: t('cook.unblock') })).toBeInTheDocument()
  })

  it('shows the Telegram button disabled with a hint when there is no link', async () => {
    await openCard('support', cookDetail({ telegramLink: null, telegramUsername: null }))

    expect(screen.queryByRole('link', { name: t('cook.telegramWrite') })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: t('cook.telegramWrite') })).toHaveAttribute('aria-disabled', 'true')
    expect(screen.getByText(t('cook.telegramWrite.none'))).toBeInTheDocument()
  })

  it('opens the Telegram link in a new tab without an opener', async () => {
    await openCard('owner', cookDetail({ telegramLink: 'https://t.me/+998901234512' }))

    const link = screen.getByRole('link', { name: t('cook.telegramWrite') })
    expect(link).toHaveAttribute('href', 'https://t.me/+998901234512')
    expect(link).toHaveAttribute('target', '_blank')
    expect(link.getAttribute('rel')).toContain('noopener')
  })
})
