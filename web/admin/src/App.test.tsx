import { render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it } from 'vitest'
import { App } from './App.tsx'

describe('App', () => {
  beforeEach(() => {
    sessionStorage.setItem(
      'oshpazim.admin.session',
      JSON.stringify({
        token: 'jwt',
        expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
        userId: 1,
        role: 'owner',
      }),
    )
  })
  afterEach(() => sessionStorage.clear())

  it('renders the admin heading inside the main landmark', () => {
    render(<App />)

    const heading = screen.getByRole('heading', { level: 1, name: 'Oshpazim admin' })
    expect(screen.getByRole('main', { name: 'Oshpazim admin' })).toContainElement(heading)
  })
})
