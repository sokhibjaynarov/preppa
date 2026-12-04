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

    const heading = screen.getByRole('heading', { level: 1, name: 'Oshpazim' })
    expect(screen.getByRole('main')).toContainElement(heading)
  })
})

describe('App roles', () => {
  it('opens the cook panel for a cook and the customer placeholder otherwise', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.reject(new TypeError('offline'))))
    const { AuthContext } = await import('./auth/useAuth.ts')
    const session = { token: 't', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 1 }

    const customer = render(
      <AuthContext value={{ status: 'ready', session: { ...session, roles: ['customer'] } }}>
        <App />
      </AuthContext>,
    )
    expect(await screen.findByText("Mijoz rejimi keyingi qadamda (6-qadam) qo'shiladi.")).toBeInTheDocument()
    customer.unmount()

    render(
      <AuthContext value={{ status: 'ready', session: { ...session, roles: ['customer', 'cook'] } }}>
        <App />
      </AuthContext>,
    )
    expect(await screen.findByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()
  })
})
