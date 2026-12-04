import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { App } from '../App.tsx'
import { AuthContext } from '../auth/useAuth.ts'
import { doneChecklist, today } from '../test/fixtures.ts'
import { customerMenu, me } from '../test/customerFixtures.ts'

const authOf = (init?: RequestInit) => new Headers(init?.headers).get('Authorization')

describe("cook's customer view", () => {
  afterEach(() => vi.unstubAllGlobals())

  it('opens as a separate read-only session from "Ko\'proq" and returns to the panel', async () => {
    const user = userEvent.setup()
    window.history.replaceState(null, '', '/?b=42&m=5')
    const answers: Record<string, unknown> = {
      'GET /api/cook/today': today(),
      'GET /api/cook/start': doneChecklist,
      'POST /api/auth/miniapp/preview': { token: 'preview-token', expiresAt: '2099-01-01T00:00:00Z' },
      'GET /api/customer/me': me({ isPreview: true, profile: null, phoneVerified: false }),
      'GET /api/customer/menus/5': customerMenu(),
    }
    const fetchMock = vi.fn((path: string, init?: RequestInit) => {
      const body = answers[`${init?.method ?? 'GET'} ${path}`]
      return Promise.resolve(new Response(body === undefined ? '' : JSON.stringify(body), { status: body === undefined ? 404 : 200 }))
    })
    vi.stubGlobal('fetch', fetchMock)

    render(
      <AuthContext value={{ status: 'ready', session: { token: 'cook-token', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 2, roles: ['cook'] } }}>
        <App />
      </AuthContext>,
    )

    await user.click(await screen.findByRole('button', { name: "Ko'proq" }))
    await user.click(await screen.findByRole('button', { name: /Mijoz ko'rinishi/ }))

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Buyurtma berish|ko'paytirish|qo'shish/ })).not.toBeInTheDocument()

    const calls = fetchMock.mock.calls.map(([path, init]) => ({ path, method: init?.method ?? 'GET', auth: authOf(init) }))
    // The preview session is asked for with the cook's token…
    expect(calls).toContainEqual({ path: '/api/auth/miniapp/preview', method: 'POST', auth: 'Bearer cook-token' })
    // …and every customer call uses only the preview token, and only reads.
    const customerCalls = calls.filter((call) => call.path.startsWith('/api/customer'))
    expect(customerCalls.length).toBeGreaterThan(0)
    expect(customerCalls.every((call) => call.auth === 'Bearer preview-token' && call.method === 'GET')).toBe(true)

    await user.click(screen.getByRole('button', { name: 'Oshpaz paneliga qaytish' }))
    expect(await screen.findByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()
  })
})
