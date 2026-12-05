import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { TabBar } from './TabBar.tsx'

describe('TabBar', () => {
  it('marks the current tab and switches on tap', async () => {
    const onSelect = vi.fn()
    render(
      <TabBar
        label="Bo'limlar"
        current="menu"
        onSelect={onSelect}
        tabs={[
          { id: 'menu', label: 'Menyu', icon: 'dish' },
          { id: 'orders', label: 'Buyurtmalarim', icon: 'receipt' },
        ]}
      />,
    )
    expect(screen.getByRole('navigation', { name: "Bo'limlar" })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Menyu' })).toHaveAttribute('aria-current', 'page')
    expect(screen.getByRole('button', { name: 'Buyurtmalarim' })).not.toHaveAttribute('aria-current')

    await userEvent.setup().click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    expect(onSelect).toHaveBeenCalledWith('orders')
  })
})
