import { render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { App } from '../App.tsx'
import { AuthContext } from '../auth/useAuth.ts'
import { customerMenu, me } from '../test/customerFixtures.ts'

// The group post's Main Mini App link: t.me/<bot>?startapp=m_<menuId>_g_<groupRef>.
vi.mock('@tma.js/sdk-react', () => ({
  retrieveRawInitData: () => 'init',
  retrieveLaunchParams: () => ({ tgWebAppStartParam: 'm_5_g_17_0123456789abcdef', tgWebAppData: { user: { first_name: 'Aziz' } } }),
}))

describe('group post button', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('opens the Mini App on that menu; the group lives only in this launch', async () => {
    window.history.replaceState(null, '', '/?b=42')
    const fetchMock = vi.fn((path: string) => {
      const body = path === '/api/customer/me' ? me() : path === '/api/customer/menus/5' ? customerMenu() : null
      return Promise.resolve(new Response(body === null ? '' : JSON.stringify(body), { status: body === null ? 404 : 200 }))
    })
    vi.stubGlobal('fetch', fetchMock)

    render(
      <AuthContext value={{ status: 'ready', session: { token: 't', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 2, roles: ['customer'] } }}>
        <App />
      </AuthContext>,
    )

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(fetchMock.mock.calls.map((call) => call[0])).toContain('/api/customer/menus/5')
    expect(window.sessionStorage.getItem('oshpazim.group.42')).toBeNull() // not kept for a later launch without a group
  })
})
