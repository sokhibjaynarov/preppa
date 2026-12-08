import { render, screen } from '@testing-library/react'
import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { App } from '../App.tsx'
import { AuthProvider } from './AuthProvider.tsx'

const sdk = vi.hoisted(() => ({
  initData: undefined as string | undefined,
  language: undefined as string | undefined,
}))

vi.mock('@tma.js/sdk-react', () => ({
  retrieveRawInitData: () => sdk.initData,
  retrieveLaunchParams: () => {
    if (sdk.initData === undefined) throw new Error('outside Telegram')
    return { tgWebAppData: { user: { language_code: sdk.language } } }
  },
}))

const session = {
  token: 'jwt',
  expiresAt: '2026-12-04T00:00:00Z',
  userId: 1,
  cookId: 2,
  roles: ['customer', 'cook'],
}

function renderApp() {
  return render(
    <StrictMode>
      <AuthProvider>
        <App />
      </AuthProvider>
    </StrictMode>,
  )
}

describe('AuthProvider', () => {
  const fetchMock = vi.fn()

  beforeEach(() => {
    sdk.initData = undefined
    sdk.language = undefined
    fetchMock.mockReset()
    vi.stubGlobal('fetch', fetchMock)
    window.history.replaceState(null, '', '/?b=42')
  })

  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('shows the no-bot message when ?b= is missing', () => {
    window.history.replaceState(null, '', '/')
    sdk.initData = 'query_id=x'
    renderApp()

    expect(screen.getByRole('alert')).toHaveTextContent('bot aniqlanmadi')
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('shows the open-in-Telegram message when there is no initData', () => {
    renderApp()

    expect(screen.getByRole('alert')).toHaveTextContent('faqat Telegram ichida')
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it('signs in and renders the app with roles', async () => {
    sdk.initData = 'query_id=x&hash=y'
    fetchMock.mockImplementation(() =>
      Promise.resolve(new Response(JSON.stringify(session), { status: 200 })),
    )
    renderApp()

    expect(screen.getByRole('status')).toHaveTextContent('Yuklanmoqda')
    // A cook session opens the cook panel (step 5).
    expect(await screen.findByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()

    const live = fetchMock.mock.calls.filter(([u, i]) => u === '/api/auth/miniapp' && !(i as RequestInit).signal?.aborted)
    expect(live).toHaveLength(1)
    const [url, init] = live[0] as [string, RequestInit]
    expect(url).toBe('/api/auth/miniapp')
    expect(init.method).toBe('POST')
    expect(JSON.parse(init.body as string)).toEqual({ botId: 42, initData: 'query_id=x&hash=y' })
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('shows the rejected message on 401', async () => {
    sdk.initData = 'query_id=x'
    fetchMock.mockImplementation(() => Promise.resolve(new Response(null, { status: 401 })))
    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent('Kirish rad etildi')
  })

  it('shows the network message on a network failure', async () => {
    sdk.initData = 'query_id=x'
    fetchMock.mockImplementation(() => Promise.reject(new TypeError('Failed to fetch')))
    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent("aloqa yo'q")
  })

  it('shows the network message on a 500', async () => {
    sdk.initData = 'query_id=x'
    fetchMock.mockImplementation(() => Promise.resolve(new Response(null, { status: 500 })))
    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent("aloqa yo'q")
  })

  it('shows the network message on a malformed 200 body', async () => {
    sdk.initData = 'query_id=x'
    fetchMock.mockImplementation(() =>
      Promise.resolve(new Response(JSON.stringify({ token: 'jwt' }), { status: 200 })),
    )
    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent("aloqa yo'q")
  })

  it('ignores the aborted first StrictMode request', async () => {
    sdk.initData = 'query_id=x'
    let call = 0
    fetchMock.mockImplementation(() => {
      call += 1
      if (call === 1) {
        // First (aborted) run resolves late with a rejection that must be ignored.
        return new Promise((resolve) => {
          setTimeout(() => resolve(new Response(null, { status: 401 })), 20)
        })
      }
      return Promise.resolve(new Response(JSON.stringify(session), { status: 200 }))
    })
    renderApp()

    expect(await screen.findByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()
    await new Promise((resolve) => setTimeout(resolve, 50))
    const signIns = fetchMock.mock.calls.filter(([u]) => u === '/api/auth/miniapp')
    expect(signIns).toHaveLength(2)
    expect((signIns[0]![1] as RequestInit).signal?.aborted).toBe(true)
    expect(screen.queryByText("Kirish rad etildi. Ilovani Telegram'dan qaytadan oching.")).not.toBeInTheDocument()
    expect(screen.getByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()
  })

  it('shows Russian text when language_code is ru', async () => {
    sdk.initData = 'query_id=x'
    sdk.language = 'ru'
    fetchMock.mockImplementation(() => Promise.resolve(new Response(null, { status: 401 })))
    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent('Вход отклонён')
  })

  // Owner, 2026-12-08: English is only the user's own choice; Telegram's "en" keeps the Uzbek default.
  it('stays Uzbek when language_code is en', async () => {
    sdk.initData = 'query_id=x'
    sdk.language = 'en'
    fetchMock.mockImplementation(() => Promise.resolve(new Response(null, { status: 401 })))
    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent('Kirish rad etildi')
  })
})
