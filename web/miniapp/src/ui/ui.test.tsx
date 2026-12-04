import { render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { Icon } from './Icon.tsx'
import { Button, Section } from './ui.tsx'

describe('Icon', () => {
  it('is decoration for assistive technology, drawn at the asked size', () => {
    const { container } = render(<Icon name="clock" size={20} />)
    const svg = container.querySelector('svg')!
    expect(svg).toHaveAttribute('aria-hidden', 'true')
    expect(svg).toHaveAttribute('width', '20')
    expect(svg.querySelector('path, polyline, circle, line, rect')).not.toBeNull()
  })
})

describe('Section', () => {
  it('is a named region when labelled, and a scroll target by id', () => {
    const { container } = render(
      <Section title="Salat" labelled id="cat-salad">
        <p>x</p>
      </Section>,
    )
    expect(screen.getByRole('region', { name: 'Salat' })).toBeInTheDocument()
    expect(container.querySelector('#cat-salad')).not.toBeNull()
  })
})

describe('Button', () => {
  it('has a soft, full-width variant and stays disabled while busy', () => {
    render(
      <Button variant="soft" block busy>
        +15 daqiqa
      </Button>,
    )
    const button = screen.getByRole('button', { name: '+15 daqiqa' })
    expect(button).toHaveAttribute('aria-busy', 'true')
    expect(button).toBeDisabled()
  })
})
