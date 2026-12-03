import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { App } from './App.tsx'

describe('App', () => {
  it('renders the app heading inside the main landmark', () => {
    render(<App />)

    const heading = screen.getByRole('heading', { level: 1, name: 'Oshpazim' })
    expect(screen.getByRole('main')).toContainElement(heading)
  })
})
