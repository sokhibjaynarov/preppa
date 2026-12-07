import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { Icon } from './Icon.tsx'
import { Button, Section, Segmented } from './ui.tsx'
import { controlBox } from './tokens.ts'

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

describe('Segmented', () => {
  it('is a radio group: one tap picks an option', async () => {
    const onChange = vi.fn()
    render(
      <Segmented
        label="To'lov"
        value="cash"
        onChange={onChange}
        options={[
          { value: 'cash', label: 'Naqd' },
          { value: 'card', label: 'Karta' },
        ]}
      />,
    )
    expect(screen.getByRole('radiogroup', { name: "To'lov" })).toBeInTheDocument()
    expect(screen.getByRole('radio', { name: 'Naqd' })).toBeChecked()
    await userEvent.setup().click(screen.getByRole('radio', { name: 'Karta' }))
    expect(onChange).toHaveBeenCalledWith('card')
  })

  it('the track is rounded to match its pills (pill radius + padding), grey, borderless; the picked pill has a shadow', () => {
    const { container } = render(
      <Segmented label="Davr" value="day" onChange={() => {}} options={[{ value: 'day', label: 'Kun' }, { value: 'week', label: 'Hafta' }]} />,
    )
    const track = container.querySelector('[role=radiogroup]')!
    const classes = track.className.split(/\s+/)
    expect(classes).toContain('rounded-[calc(var(--radius-control)+0.25rem)]')
    expect(classes).toContain('bg-tg-hint/15')
    expect(classes).toContain('p-1')
    expect(classes).not.toContain('border')
    expect(container.querySelector('[role=radiogroup] label')!.className).toContain('has-checked:shadow-sm')
  })

  it('each segment is a 44 px tap target (controlBox), not only the outer group', () => {
    const { container } = render(
      <Segmented
        label="Davr"
        value="day"
        onChange={() => {}}
        options={[
          { value: 'day', label: 'Kun' },
          { value: 'week', label: 'Hafta' },
          { value: 'month', label: 'Oy' },
        ]}
      />,
    )
    const group = container.querySelector('[role=radiogroup]')
    const labels = [...container.querySelectorAll('[role=radiogroup] label')]
    expect(labels).toHaveLength(3)
    for (const label of labels) {
      expect(label.className.split(/\s+/)).toEqual(expect.arrayContaining(controlBox.split(' ')))
    }
    // The padded wrapper must not be the only 44 px box: its padding would shrink the segments.
    expect(group?.className ?? '').not.toContain('min-h-11')
  })
})
