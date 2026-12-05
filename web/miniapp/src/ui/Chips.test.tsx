import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Chips } from './Chips.tsx'

function setup(reducedMotion: boolean) {
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: reducedMotion && query.includes('reduce'), media: query }))
  render(
    <>
      <Chips
        label="Kategoriyalar"
        items={[
          { target: 'cat-first_course', label: '1-taom' },
          { target: 'cat-salad', label: 'Salat' },
        ]}
      />
      <section id="cat-first_course" />
      <section id="cat-salad" />
    </>,
  )
  const salad = document.getElementById('cat-salad')!
  salad.scrollIntoView = vi.fn()
  return salad
}

describe('Chips', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('jumps to the category without animation when the user asked for reduced motion', async () => {
    const salad = setup(true)
    await userEvent.setup().click(screen.getByRole('button', { name: 'Salat' }))
    expect(salad.scrollIntoView).toHaveBeenCalledWith({ behavior: 'auto', block: 'start' })
    expect(screen.getByRole('button', { name: 'Salat' })).toHaveAttribute('aria-current', 'true')
    expect(screen.getByRole('button', { name: '1-taom' })).not.toHaveAttribute('aria-current')
  })

  it('scrolls smoothly otherwise', async () => {
    const salad = setup(false)
    await userEvent.setup().click(screen.getByRole('button', { name: 'Salat' }))
    expect(salad.scrollIntoView).toHaveBeenCalledWith({ behavior: 'smooth', block: 'start' })
  })

  it('is a named navigation', () => {
    setup(false)
    expect(screen.getByRole('navigation', { name: 'Kategoriyalar' })).toBeInTheDocument()
  })
})
