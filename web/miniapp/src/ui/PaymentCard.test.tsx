import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useState } from 'react'
import { describe, expect, it, vi } from 'vitest'
import { CardDetails, CardField } from './PaymentCard.tsx'

function Harness({ initial = '', onValue }: { initial?: string; onValue?: (value: string) => void }) {
  const [value, setValue] = useState(initial)
  return (
    <CardField
      label="Karta raqami"
      value={value}
      onChange={(next) => {
        setValue(next)
        onValue?.(next)
      }}
    />
  )
}

describe('CardField', () => {
  it('shows the number as 4-4-4-4 while it keeps only the digits', async () => {
    const seen = vi.fn()
    render(<Harness onValue={seen} />)
    const field = screen.getByLabelText('Karta raqami')
    expect(field).toHaveAttribute('inputmode', 'numeric')
    await userEvent.type(field, '8600000000000007')
    expect(field).toHaveValue('8600 0000 0000 0007')
    expect(seen).toHaveBeenLastCalledWith('8600000000000007')
  })

  it('takes a pasted number with dashes and cuts extra digits', async () => {
    const seen = vi.fn()
    render(<Harness onValue={seen} />)
    const field = screen.getByLabelText('Karta raqami')
    field.focus()
    await userEvent.paste('8600-1234-5678-9012-99 a')
    expect(field).toHaveValue('8600 1234 5678 9012')
    expect(seen).toHaveBeenLastCalledWith('8600123456789012')
  })

  it('hints at 16 digits', () => {
    render(<Harness />)
    expect(screen.getByText('16 ta raqam')).toBeInTheDocument()
  })
})

describe('CardDetails', () => {
  it('shows the full number, holder and bank, and copies the digits', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined)
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true })
    render(<CardDetails card={{ number: '8600000000000007', holder: 'Dilnoza R.', bank: 'Kapitalbank' }} />)
    expect(screen.getByText('Oshpaz kartasi')).toBeInTheDocument()
    expect(screen.getByText('8600 0000 0000 0007')).toBeInTheDocument()
    expect(screen.getByText('Kapitalbank').closest('p')).toHaveTextContent('Dilnoza R. · Kapitalbank')
    await userEvent.click(screen.getByRole('button', { name: 'Raqamni nusxalash' }))
    expect(writeText).toHaveBeenCalledWith('8600000000000007')
    expect(await screen.findByText('Karta raqami nusxalandi')).toBeInTheDocument()
  })

  it('works without a holder or bank', () => {
    render(<CardDetails card={{ number: '8600123456789012', holder: null }} />)
    expect(screen.getByText('8600 1234 5678 9012')).toBeInTheDocument()
  })
})
