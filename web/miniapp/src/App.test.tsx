import { render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { App } from './App.tsx'
import { AuthProvider } from './auth/AuthProvider.tsx'

vi.mock('@tma.js/sdk-react', () => ({
  retrieveRawInitData: () => undefined,
  retrieveLaunchParams: () => {
    throw new Error('outside Telegram')
  },
}))

describe('App', () => {
  it('renders the app heading inside the main landmark', () => {
    render(
      <AuthProvider>
        <App />
      </AuthProvider>,
    )

    const heading = screen.getByRole('heading', { level: 1, name: 'Preppa' })
    expect(screen.getByRole('main')).toContainElement(heading)
  })
})

describe('App roles', () => {
  it('opens the cook panel for a cook and the customer app otherwise', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new TypeError('offline'))))
    const { AuthContext } = await import('./auth/useAuth.ts')
    const session = { token: 't', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 1 }

    const customer = render(
      <AuthContext value={{ status: 'ready', session: { ...session, roles: ['customer'] } }}>
        <App />
      </AuthContext>,
    )
    expect(await screen.findByRole('navigation', { name: "Mijoz bo'limlari" })).toBeInTheDocument()
    customer.unmount()

    render(
      <AuthContext value={{ status: 'ready', session: { ...session, roles: ['cook'] } }}>
        <App />
      </AuthContext>,
    )
    expect(await screen.findByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()
  })
})

describe('App after "Egasini bo\'shatish"', () => {
  it('a cook token answered 401 cook_owner_changed shows "no longer the owner" instead of the panel', async () => {
    const { t } = await import('./i18n/index.ts')
    vi.stubGlobal(
      'fetch',
      vi.fn(() =>
        Promise.resolve(
          new Response(JSON.stringify({ code: 'cook_owner_changed' }), {
            status: 401,
            headers: { 'Content-Type': 'application/problem+json' },
          }),
        ),
      ),
    )
    const { AuthContext } = await import('./auth/useAuth.ts')
    const session = { token: 't', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 1, roles: ['cook' as const] }

    render(
      <AuthContext value={{ status: 'ready', session }}>
        <App />
      </AuthContext>,
    )

    expect(await screen.findByRole('alert')).toHaveTextContent(t('code_cook_owner_changed'))
    expect(screen.queryByRole('navigation', { name: 'Oshpaz paneli' })).not.toBeInTheDocument()
  })

  it('any other 401 with no way to sign in again: one screen says to open the app from the bot', async () => {
    const { t } = await import('./i18n/index.ts')
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response(JSON.stringify({ code: 'other' }), { status: 401 }))))
    const { AuthContext } = await import('./auth/useAuth.ts')
    const session = { token: 't', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 1, roles: ['cook' as const] }

    render(
      <AuthContext value={{ status: 'ready', session }}>
        <App />
      </AuthContext>,
    )

    expect(await screen.findByRole('alert')).toHaveTextContent(t('sessionExpired'))
    expect(screen.queryByText(t('code_cook_owner_changed'))).not.toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Oshpaz paneli' })).not.toBeInTheDocument()
  })
})
