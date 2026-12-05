import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { Hero, Progress, Stat, StatusPill, Tile, TileGrid } from './display.tsx'

function fill(bar: HTMLElement): HTMLElement {
  return bar.firstElementChild as HTMLElement
}

describe('Progress', () => {
  it('stops at the threshold when an address goes past it (12 of 10)', () => {
    render(<Progress value={12} max={10} label="Uzcard" />)
    const bar = screen.getByRole('progressbar', { name: 'Uzcard' })
    expect(bar).toHaveAttribute('aria-valuenow', '10')
    expect(bar).toHaveAttribute('aria-valuemax', '10')
    expect(fill(bar).style.width).toBe('100%')
  })

  it('fills in proportion and shows its text', () => {
    render(
      <Progress value={7} max={10} label="Navitas">
        Tekin yetkazishgacha yana 3 ta
      </Progress>,
    )
    expect(fill(screen.getByRole('progressbar', { name: 'Navitas' })).style.width).toBe('70%')
    expect(screen.getByText('Tekin yetkazishgacha yana 3 ta')).toBeInTheDocument()
  })
})

describe('Tile', () => {
  it('is a button in a list that runs its action', async () => {
    const onClick = vi.fn()
    render(
      <TileGrid>
        <Tile icon="receipt" label="Xulosa" onClick={onClick} />
      </TileGrid>,
    )
    await userEvent.setup().click(screen.getByRole('button', { name: 'Xulosa' }))
    expect(onClick).toHaveBeenCalledOnce()
    expect(screen.getByRole('listitem')).toBeInTheDocument()
  })
})

describe('Hero', () => {
  it('shows the label, the big value, the aside and its stats', () => {
    render(
      <Hero badge={<StatusPill tone="success">Qabul ochiq</StatusPill>} label="Qabul yopilishiga" value="1:24:10" aside="12:30–13:00">
        <Stat value="23" label="buyurtma" />
      </Hero>,
    )
    for (const text of ['Qabul ochiq', 'Qabul yopilishiga', '1:24:10', '12:30–13:00', 'buyurtma']) {
      expect(screen.getByText(text)).toBeInTheDocument()
    }
    expect(screen.getByText('buyurtma').closest('div')).toHaveTextContent('23')
  })

  // Layout is not measured in happy-dom: the class is the contract, checked by eye at 320 px (review focus 4).
  it('moves the aside under the value when both do not fit, instead of squeezing the value apart', () => {
    render(<Hero label="Qabul yopilishiga" value="1:24:10" aside="Yetkazish: 12:30–13:30" />)
    expect(screen.getByText('1:24:10').parentElement?.parentElement).toHaveClass('flex-wrap')
  })
})
