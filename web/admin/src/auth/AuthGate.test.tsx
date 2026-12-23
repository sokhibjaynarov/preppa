import { Text } from '@astryxdesign/core/Text'
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { t } from '../i18n/index.ts'
import { AuthGate } from './AuthGate.tsx'

const KEY = 'preppa.admin.session'
const CALLBACK = 'preppaTelegramAuth'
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

async function widgetReady() {
  await waitFor(() => expect(widgetScripts()).toHaveLength(1))
}

async function fireWidgetAuth() {
  const callback = (window as unknown as Record<string, (user: unknown) => void>)[CALLBACK]
  await act(async () => {
    callback(WIDGET_USER)
  })
}

describe('AuthGate', () => {
  beforeEach(() => {
    vi.stubEnv('VITE_PLATFORM_BOT_USERNAME', 'preppa_platform_bot')
    sessionStorage.clear()
  })
  afterEach(() => {
    vi.unstubAllEnvs()
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
    sessionStorage.clear()
  })

  it('shows the login page without a session', async () => {
    renderGate()
    await widgetReady()

    expect(screen.getByRole('heading', { level: 1, name: t('login.title') })).toBeInTheDocument()
    expect(screen.queryByText('App content')).not.toBeInTheDocument()
    expect(widgetScripts()[0]?.getAttribute('data-telegram-login')).toBe('preppa_platform_bot')
    expect(widgetScripts()[0]?.getAttribute('data-size')).toBe('large')
    expect(widgetScripts()[0]?.hasAttribute('data-request-access')).toBe(false)
  })

  it('appends exactly one widget script under StrictMode', async () => {
    const appended: Node[] = []
    const original = Element.prototype.appendChild
    vi.spyOn(Element.prototype, 'appendChild').mockImplementation(function <T extends Node>(
      this: Element,
      node: T,
    ): T {
      appended.push(node)
      return original.call(this, node) as T
    })

    renderGate()
    await widgetReady()
    await new Promise((resolve) => setTimeout(resolve, 20))

    expect(appended.filter((n) => n instanceof HTMLScriptElement)).toHaveLength(1)
    expect(widgetScripts()).toHaveLength(1)
  })

  it('removes the global callback on unmount', async () => {
    const { unmount } = renderGate()
    await widgetReady()
    expect((window as unknown as Record<string, unknown>)[CALLBACK]).toBeTypeOf('function')

    unmount()

    expect((window as unknown as Record<string, unknown>)[CALLBACK]).toBeUndefined()
    expect(widgetScripts()).toHaveLength(0)
  })

  it("says so when Telegram's script does not load, and puts it in again on request", async () => {
    renderGate()
    await widgetReady()
    expect(screen.queryByRole('button', { name: t('common.retry') })).not.toBeInTheDocument()

    act(() => void widgetScripts()[0]!.dispatchEvent(new Event('error')))

    expect(screen.getByText(t('login.error.generic'))).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: t('common.retry') }))
    await widgetReady()
    expect(screen.queryByText(t('login.error.generic'))).not.toBeInTheDocument()

    // The new script signs in like the first one.
    expect((window as unknown as Record<string, unknown>)[CALLBACK]).toBeTypeOf('function')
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
    expect(sessionStorage.getItem(KEY)).toBeNull()
  })

  it('stores the session and shows the app after widget auth', async () => {
    const body = session(3_600_000)
    const fetchMock = vi.fn().mockResolvedValue(Response.json(body))
    vi.stubGlobal('fetch', fetchMock)
    renderGate()
    await widgetReady()

    await fireWidgetAuth()

    expect(await screen.findByText('App content')).toBeInTheDocument()
    expect(fetchMock).toHaveBeenCalledWith(
      '/api/auth/admin',
      expect.objectContaining({ method: 'POST', body: JSON.stringify(WIDGET_USER) }),
    )
    expect(JSON.parse(sessionStorage.getItem(KEY) ?? 'null')).toEqual(body)
  })

  it('shows the spinner while signing in and keeps the app hidden', async () => {
    let resolveFetch: (r: Response) => void = () => {}
    vi.stubGlobal(
      'fetch',
      vi.fn().mockReturnValue(new Promise<Response>((resolve) => (resolveFetch = resolve))),
    )
    renderGate()
    await widgetReady()

    await fireWidgetAuth()

    expect(screen.getAllByText(t('login.loading')).length).toBeGreaterThan(0)
    expect(widgetScripts()).toHaveLength(0)
    await act(async () => resolveFetch(Response.json(session(3_600_000))))
    expect(await screen.findByText('App content')).toBeInTheDocument()
  })

  it.each([
    ['401', new Response(null, { status: 401 }), 'login.error.rejected'],
    ['400', new Response(null, { status: 400 }), 'login.error.rejected'],
    ['500', new Response(null, { status: 500 }), 'login.error.generic'],
    ['403', new Response(null, { status: 403 }), 'login.error.notAdmin'],
    ['malformed 200', Response.json({ token: 1 }), 'login.error.generic'],
  ] as const)('shows the message and brings the widget back on %s', async (_name, response, key) => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(response))
    renderGate()
    await widgetReady()

    await fireWidgetAuth()

    expect(await screen.findByText(t(key))).toBeInTheDocument()
    expect(screen.queryByText('App content')).not.toBeInTheDocument()
    await widgetReady()
    expect((window as unknown as Record<string, unknown>)[CALLBACK]).toBeTypeOf('function')
  })

  it('shows a generic error on a network failure and the widget comes back', async () => {
    vi.stubGlobal('fetch', vi.fn().mockRejectedValue(new TypeError('offline')))
    renderGate()
    await widgetReady()

    await fireWidgetAuth()

    expect(await screen.findByText(t('login.error.generic'))).toBeInTheDocument()
    await widgetReady()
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
    await widgetReady()

    expect(screen.queryByText('App content')).not.toBeInTheDocument()
    await fireWidgetAuth()

    expect(await screen.findByText('App content')).toBeInTheDocument()
  })
})
