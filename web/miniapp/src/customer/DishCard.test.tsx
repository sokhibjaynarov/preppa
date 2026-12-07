import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import type { CustomerMenuItem } from '../api/customerTypes.ts'
import { DishCard } from './DishCard.tsx'

const plov: CustomerMenuItem = {
  id: 11,
  dishId: 1,
  name: 'Plov',
  description: 'Guruch, sabzi',
  category: 'second_course',
  photoUrl: null,
  price: 30000,
  remaining: 3,
  soldOut: false,
}

function Card({ item = plov, max = 3, start = 0 }: { item?: CustomerMenuItem; max?: number; start?: number }) {
  const [qty, setQty] = useState(start)
  return (
    <ul>
      <DishCard item={item} qty={qty} max={max} readOnly={false} onChange={setQty} />
    </ul>
  )
}

describe('DishCard', () => {
  it('the "Qo\'shish" button and the stepper that replaces it are the same width (no jump when a dish is added)', async () => {
    render(<Card />)
    const add = screen.getByRole('button', { name: /Plov/ })
    expect(add).toHaveClass('w-32')
    await userEvent.setup().click(add)
    expect(screen.getByRole('group', { name: 'Plov' })).toHaveClass('w-32')
  })

  it('leaves no empty photo space for a dish without a photo', () => {
    const { container } = render(<Card />)
    expect(container.querySelector('img')).toBeNull()
    expect(screen.getByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.getByText("30 000 so'm")).toBeInTheDocument()
    expect(screen.getByText('3 ta qoldi')).toBeInTheDocument()
  })

  it('shows the photo full width when there is one', () => {
    const { container } = render(<Card item={{ ...plov, photoUrl: 'https://img.example/plov.webp' }} />)
    expect(container.querySelector('img')).toHaveAttribute('src', 'https://img.example/plov.webp')
  })

  it('marks a sold-out dish "Tugadi" with no buttons', () => {
    render(<Card item={{ ...plov, remaining: 0, soldOut: true }} />)
    const card = screen.getByRole('heading', { name: 'Plov' }).closest('li')!
    expect(card).toHaveAttribute('data-sold-out')
    expect(screen.getByText('Tugadi')).toBeInTheDocument()
    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })

  it('"Qo\'shish" adds one and hands focus to the stepper; the last "−" brings it back', async () => {
    const user = userEvent.setup()
    render(<Card />)

    await user.click(screen.getByRole('button', { name: "Plov: qo'shish" }))
    expect(screen.getByRole('status', { name: 'Plov soni' })).toHaveTextContent('1')
    expect(screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" })).toHaveFocus()

    await user.click(screen.getByRole('button', { name: 'Plov: bittaga kamaytirish' }))
    expect(screen.getByRole('button', { name: "Plov: qo'shish" })).toHaveFocus()
  })

  it('stops "+" at the portions left', () => {
    render(<Card start={2} max={2} />)
    expect(screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" })).toBeDisabled()
  })

  it('reports changes to the cart', async () => {
    const onChange = vi.fn()
    render(
      <ul>
        <DishCard item={plov} qty={0} max={3} readOnly={false} onChange={onChange} />
      </ul>,
    )
    await userEvent.setup().click(screen.getByRole('button', { name: "Plov: qo'shish" }))
    expect(onChange).toHaveBeenCalledWith(1)
  })
})
