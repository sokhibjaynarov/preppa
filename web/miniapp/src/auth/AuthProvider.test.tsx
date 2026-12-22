import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { App } from '../App.tsx'
import { customerMenu, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { doneChecklist, today } from '../test/fixtures.ts'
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

// A 12-hour token runs out while the app stays open; Telegram's initData is good for 24 hours.
describe('AuthProvider: signing in again', () => {
  type Answer = Response | Promise<Response>
  const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status })

  /** The API: sign-ins answered in turn (the last one repeats); any other path from `routes`, 401 unless its token is `valid`. */
  function stubApi({ signIns, valid, routes, code }: { signIns: (() => Answer)[]; valid: string[]; routes: Record<string, unknown>; code?: string }) {
    let turn = 0
    const fetchMock = vi.fn((path: string, init?: RequestInit): Promise<Response> => {
      if (path === '/api/auth/miniapp') return Promise.resolve(signIns[Math.min(turn++, signIns.length - 1)]!())
      const token = (init!.headers as Record<string, string>).Authorization!.replace('Bearer ', '')
      if (!valid.includes(token)) return Promise.resolve(json(code ? { code } : {}, 401))
      return Promise.resolve(path in routes ? json(routes[path]) : json({ code: 'not_found' }, 404))
    })
    vi.stubGlobal('fetch', fetchMock)
    return { signIns: () => fetchMock.mock.calls.filter(([path]) => path === '/api/auth/miniapp').map(([, init]) => JSON.parse(init!.body as string) as unknown), fetchMock }
  }

  const signedIn = (token: string, role: 'customer' | 'cook') => () => json({ ...session, token, roles: [role] })
  const refused = () => new Response(null, { status: 401 })
  const customerRoutes = {
    '/api/customer/me': me(),
    '/api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
    '/api/customer/menus/5': customerMenu(),
    '/api/customer/addresses': [],
  }
  const cookRoutes = { '/api/cook/today': today(), '/api/cook/start': doneChecklist, '/api/cook/settings': { displayName: 'Malika', language: 'uz' } }

  // Without StrictMode: its second run would add a sign-in of its own.
  const renderOnce = () =>
    render(
      <AuthProvider>
        <App />
      </AuthProvider>,
    )

  beforeEach(() => {
    sdk.initData = 'query_id=x&hash=y'
    sdk.language = undefined
    window.history.replaceState(null, '', '/?b=42')
  })

  afterEach(() => vi.unstubAllGlobals())

  it('no connection at the start: a button tries once more, and the app opens', async () => {
    const api = stubApi({ signIns: [() => Promise.reject(new TypeError('Failed to fetch')), signedIn('jwt', 'customer')], valid: ['jwt'], routes: customerRoutes })
    renderOnce()

    expect(await screen.findByRole('alert')).toHaveTextContent("aloqa yo'q")
    expect(api.signIns()).toHaveLength(1)
    await userEvent.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(api.signIns()).toEqual([{ botId: 42, initData: 'query_id=x&hash=y' }, { botId: 42, initData: 'query_id=x&hash=y' }])
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('a refused sign-in has no such button: the same initData would be refused again', async () => {
    stubApi({ signIns: [refused], valid: [], routes: {} })
    renderOnce()

    expect(await screen.findByRole('alert')).toHaveTextContent('Kirish rad etildi')
    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })

  it('a token that ran out is renewed once for all requests, and the screens never notice', async () => {
    const api = stubApi({ signIns: [signedIn('old', 'customer'), signedIn('new', 'customer')], valid: ['new'], routes: customerRoutes })
    renderOnce()

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.getByText('Malika opa')).toBeInTheDocument()
    expect(api.signIns()).toEqual([{ botId: 42, initData: 'query_id=x&hash=y' }, { botId: 42, initData: 'query_id=x&hash=y' }])
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('initData that is too old: one screen says to open the app from the bot again', async () => {
    stubApi({ signIns: [signedIn('old', 'customer'), refused], valid: [], routes: customerRoutes })
    renderOnce()

    expect(await screen.findByRole('alert')).toHaveTextContent('Sessiya muddati tugadi. Ilovani yopib, botdan qaytadan oching.')
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
  })

  it('a kitchen that is no longer theirs: the person comes back as a customer', async () => {
    const api = stubApi({
      signIns: [signedIn('cook', 'cook'), signedIn('customer', 'customer')],
      valid: ['customer'],
      routes: customerRoutes,
      code: 'cook_owner_changed',
    })
    renderOnce()

    expect(await screen.findByRole('navigation', { name: "Mijoz bo'limlari" })).toBeInTheDocument()
    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Oshpaz paneli' })).not.toBeInTheDocument()
    expect(api.signIns()).toHaveLength(2)
  })

  it('a kitchen that is no longer theirs and initData too old, or no connection: the panel is gone all the same', async () => {
    const { t } = await import('../i18n/index.ts')
    for (const second of [refused, () => Promise.reject(new TypeError('offline'))]) {
      stubApi({ signIns: [signedIn('cook', 'cook'), second], valid: [], routes: {}, code: 'cook_owner_changed' })
      const view = renderOnce()
      expect(await screen.findByRole('alert')).toHaveTextContent(t('code_cook_owner_changed'))
      expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
      view.unmount()
    }
  })

  it("the cook's customer view asks for a new preview session with the renewed token", async () => {
    let previews = 0
    const api = stubApi({ signIns: [signedIn('cook-1', 'cook'), signedIn('cook-2', 'cook')], valid: ['cook-1'], routes: cookRoutes })
    const inner = api.fetchMock.getMockImplementation()!
    let expired = false
    api.fetchMock.mockImplementation((path, init) => {
      const token = (init?.headers as Record<string, string> | undefined)?.Authorization?.replace('Bearer ', '')
      if (path === '/api/auth/miniapp/preview') {
        if (expired && token === 'cook-1') return Promise.resolve(json({}, 401))
        previews++
        // The first preview token has run out by the time it is used, together with the cook's own.
        expired = true
        return Promise.resolve(json({ token: `preview-${previews}`, expiresAt: '2099-01-01T00:00:00Z' }))
      }
      if (path.startsWith('/api/customer')) {
        return Promise.resolve(token === 'preview-2' ? json((customerRoutes as Record<string, unknown>)[path] ?? null) : json({}, 401))
      }
      return inner(path, init)
    })
    renderOnce()

    await screen.findByRole('navigation', { name: 'Oshpaz paneli' })
    await userEvent.click(screen.getByRole('button', { name: "Ko'proq" }))
    await userEvent.click(await screen.findByRole('button', { name: /Mijoz ko'rinishi/ }))

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    await waitFor(() => expect(previews).toBe(2))
    expect(api.signIns()).toHaveLength(2)
  })
})
