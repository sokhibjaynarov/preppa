import { render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { App } from './App.tsx'
import { AuthProvider } from './auth/AuthProvider.tsx'

vi.mock('@telegram-apps/sdk-react', () => ({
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
