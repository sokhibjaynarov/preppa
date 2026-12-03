import { Text } from '@astryxdesign/core/Text'
import { act, render, screen, waitFor } from '@testing-library/react'
import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { t } from '../i18n/index.ts'
import { AuthGate } from './AuthGate.tsx'

const KEY = 'oshpazim.admin.session'
const CALLBACK = 'oshpazimTelegramAuth'
const WIDGET_USER = { id: 42, first_name: 'Ada', auth_date: 1_700_000_000, hash: 'abc' }

function session(expiresInMs: number) {
  return {
    token: 'jwt-token',
    expiresAt: new Date(Date.now() + expiresInMs).toISOString(),
    userId: 42,
    role: 'owner' as const,
  }
}

function renderGate() {
  return render(
    <StrictMode>
      <AuthGate>
        <Text>App content</Text>
      </AuthGate>
    </StrictMode>,
  )
}

function widgetScripts() {
  return document.querySelectorAll('script[data-telegram-login]')
}

async function fireWidgetAuth() {
  const callback = (window as unknown as Record<string, (user: unknown) => void>)[CALLBACK]
  await act(async () => {
    callback(WIDGET_USER)
  })
}

describe('AuthGate', () => {
  beforeEach(() => {
    vi.stubEnv('VITE_PLATFORM_BOT_USERNAME', 'oshpazim_platform_bot')
    sessionStorage.clear()
  })
  afterEach(() => {
    vi.unstubAllEnvs()
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
    sessionStorage.clear()
  })

  it('shows the login page without a session', () => {
    renderGate()

    expect(screen.getByRole('heading', { level: 1, name: t('login.title') })).toBeInTheDocument()
    expect(screen.queryByText('App content')).not.toBeInTheDocument()
    expect(widgetScripts()).toHaveLength(1)
    expect(widgetScripts()[0]?.getAttribute('data-telegram-login')).toBe('oshpazim_platform_bot')
    expect(widgetScripts()[0]?.getAttribute('data-size')).toBe('large')
  })

  it('removes the global callback on unmount', () => {
    const { unmount } = renderGate()
    expect((window as unknown as Record<string, unknown>)[CALLBACK]).toBeTypeOf('function')

    unmount()

    expect((window as unknown as Record<string, unknown>)[CALLBACK]).toBeUndefined()
    expect(widgetScripts()).toHaveLength(0)
  })

  it('shows a configuration message when the bot username is missing', () => {
    vi.stubEnv('VITE_PLATFORM_BOT_USERNAME', '')
    renderGate()

    expect(screen.getByText(t('login.error.config'))).toBeInTheDocument()
    expect(widgetScripts()).toHaveLength(0)
  })

  it('restores an unexpired session from sessionStorage', () => {
    sessionStorage.setItem(KEY, JSON.stringify(session(60_000)))
    renderGate()

    expect(screen.getByText('App content')).toBeInTheDocument()
  })

  it('shows the login page when the stored session is expired', () => {
    sessionStorage.setItem(KEY, JSON.stringify(session(-1_000)))
    renderGate()

    expect(screen.queryByText('App content')).not.toBeInTheDocument()
    expect(sessionStorage.getItem(KEY)).toBeNull()
  })

  it('shows the login page when the stored session is unparsable', () => {
    sessionStorage.setItem(KEY, '{not json')
    renderGate()

    expect(screen.queryByText('App content')).not.toBeInTheDocument()
  })

  it('stores the session and shows the app after widget auth', async () => {
    const body = session(3_600_000)
    const fetchMock = vi.fn().mockResolvedValue(Response.json(body))
    vi.stubGlobal('fetch', fetchMock)
    renderGate()

    await fireWidgetAuth()

    expect(await screen.findByText('App content')).toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/auth/admin',
      expect.objectContaining({ method: 'POST', body: JSON.stringify(WIDGET_USER) }),
    )
    expect(JSON.parse(sessionStorage.getItem(KEY) ?? 'null')).toEqual(body)
  })

  it('shows the not-an-admin message on 403', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 403 })))
    renderGate()

    await fireWidgetAuth()

    expect(await screen.findByText(t('login.error.notAdmin'))).toBeInTheDocument()
    expect(screen.queryByText('App content')).not.toBeInTheDocument()
  })

  it('shows the rejected message on 401', async () => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 401 })))
    renderGate()

    await fireWidgetAuth()

    expect(await screen.findByText(t('login.error.rejected'))).toBeInTheDocument()
  })

  it('shows a generic error on a network failure and a malformed 200', async () => {
    const fetchMock = vi.fn().mockRejectedValueOnce(new TypeError('offline'))
    vi.stubGlobal('fetch', fetchMock)
    renderGate()

    await fireWidgetAuth()
    expect(await screen.findByText(t('login.error.generic'))).toBeInTheDocument()

    fetchMock.mockResolvedValueOnce(Response.json({ token: 1 }))
    await fireWidgetAuth()
    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(2))
    expect(await screen.findByText(t('login.error.generic'))).toBeInTheDocument()
    expect(screen.queryByText('App content')).not.toBeInTheDocument()
  })

  it('works when sessionStorage throws', async () => {
    vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => {
      throw new Error('blocked')
    })
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked')
    })
    vi.spyOn(Storage.prototype, 'removeItem').mockImplementation(() => {
      throw new Error('blocked')
    })
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json(session(3_600_000))))
    renderGate()

    expect(screen.queryByText('App content')).not.toBeInTheDocument()
    await fireWidgetAuth()

    expect(await screen.findByText('App content')).toBeInTheDocument()
  })
})
