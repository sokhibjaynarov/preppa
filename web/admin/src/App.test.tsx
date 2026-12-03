import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { App } from './App.tsx'

describe('App', () => {
  it('renders the admin heading inside the main landmark', () => {
    render(<App />)

    const heading = screen.getByRole('heading', { level: 1, name: 'Oshpazim admin' })
    expect(screen.getByRole('main', { name: 'Oshpazim admin' })).toContainElement(heading)
  })
})
