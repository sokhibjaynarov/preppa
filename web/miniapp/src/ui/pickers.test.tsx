import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { DayChips } from './DayChips.tsx'
import { PhotoPicker, TimeRange } from './ui.tsx'

describe('DayChips (Ish kunlari)', () => {
  const props = { label: 'Ish kunlari', days: [1, 2, 3, 4, 5, 6, 7] as const, name: (day: number) => ['Du', 'Se', 'Ch', 'Pa', 'Ju', 'Sh', 'Ya'][day - 1]! }

  it('seven equal chips in one row, each a real checkbox with a 44 px tap target', () => {
    const { container } = render(<DayChips {...props} value={[1, 2, 3]} onChange={() => {}} />)

    const grid = container.querySelector('.grid')!
    expect(grid).toHaveClass('grid-cols-7') // minmax(0, 1fr) columns: they cannot wrap, "Ya" never falls to a second line
    const boxes = within(grid as HTMLElement).getAllByRole('checkbox')
    expect(boxes.map((box) => box.closest('label')!.textContent)).toEqual(['Du', 'Se', 'Ch', 'Pa', 'Ju', 'Sh', 'Ya'])
    for (const box of boxes) expect(box.closest('label')).toHaveClass('min-h-11')
    expect(boxes.map((box) => (box as HTMLInputElement).checked)).toEqual([true, true, true, false, false, false, false])
    expect(screen.getByRole('group', { name: 'Ish kunlari' })).toBeInTheDocument()
  })

  it('a tap adds or removes the day, keeping the list in week order', async () => {
    const onChange = vi.fn()
    render(<DayChips {...props} value={[1, 5]} onChange={onChange} />)
    const user = userEvent.setup()

    await user.click(screen.getByRole('checkbox', { name: 'Sh' }))
    expect(onChange).toHaveBeenLastCalledWith([1, 5, 6])
    await user.click(screen.getByRole('checkbox', { name: 'Se' }))
    expect(onChange).toHaveBeenLastCalledWith([1, 2, 5])
    await user.click(screen.getByRole('checkbox', { name: 'Du' }))
    expect(onChange).toHaveBeenLastCalledWith([5])
  })

  it('the chosen chip is the accent fill', () => {
    render(<DayChips {...props} value={[2]} onChange={() => {}} />)
    expect(screen.getByRole('checkbox', { name: 'Se' }).closest('label')).toHaveClass('has-checked:bg-tg-button', 'has-checked:text-tg-button-text')
  })
})

describe('PhotoPicker', () => {
  it('without a photo: a placeholder tile and "Rasm qo\'shish"; with one: the photo and "Rasmni almashtirish"', () => {
    const { rerender } = render(<PhotoPicker label="Rasm" url={null} alt="" onFile={() => {}} />)
    expect(screen.getByRole('button', { name: "Rasm qo'shish" })).toBeInTheDocument()
    expect(screen.queryByRole('img')).not.toBeInTheDocument()

    rerender(<PhotoPicker label="Rasm" url="https://img.test/a.webp" alt="Plov" onFile={() => {}} />)
    expect(screen.getByRole('button', { name: 'Rasmni almashtirish' })).toBeInTheDocument()
    expect(screen.getByRole('img', { name: 'Plov' })).toHaveAttribute('src', 'https://img.test/a.webp')
  })

  it('the file input is hidden (no English "Choose File"), takes JPEG, PNG or WebP, and the button opens it', async () => {
    const onFile = vi.fn()
    render(<PhotoPicker label="Rasm" url={null} alt="" onFile={onFile} />)
    const input = screen.getByLabelText('Rasm') as HTMLInputElement
    const click = vi.spyOn(input, 'click')

    expect(input).toHaveClass('sr-only')
    expect(input).toHaveAttribute('accept', 'image/jpeg,image/png,image/webp')
    const user = userEvent.setup()
    await user.click(screen.getByRole('button', { name: "Rasm qo'shish" }))
    expect(click).toHaveBeenCalled()

    const file = new File([new Uint8Array([1])], 'a.jpg', { type: 'image/jpeg' })
    await user.upload(input, file)
    expect(onFile).toHaveBeenCalledWith(file)
  })

  it('while uploading the button is disabled and says so', () => {
    render(<PhotoPicker label="Rasm" url={null} alt="" onFile={() => {}} busy />)
    expect(screen.getByRole('button', { name: 'Yuklanmoqda…' })).toBeDisabled()
  })
})

describe('TimeRange', () => {
  it('one group label and short dan / gacha labels, so both inputs sit level; the accessible names stay full', () => {
    render(<TimeRange legend="Yetkazish vaqti" from="08:00" to="" onFrom={() => {}} onTo={() => {}} fromName="Yetkazish boshlanishi" toName="Yetkazish tugashi" />)

    const group = screen.getByRole('group', { name: 'Yetkazish vaqti' })
    expect(within(group).getByText('dan')).toBeInTheDocument()
    expect(within(group).getByText('gacha')).toBeInTheDocument()
    expect(screen.getByLabelText('Yetkazish boshlanishi')).toHaveValue('08:00')
    expect(screen.getByLabelText('Yetkazish tugashi')).toHaveValue('')
    expect(group.querySelector('.grid')).toHaveClass('grid-cols-2', 'items-end')
  })
})
