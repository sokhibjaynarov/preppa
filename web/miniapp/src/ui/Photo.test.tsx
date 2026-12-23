import { fireEvent, render, screen } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { Photo } from './Photo.tsx'

const photo = (name: string, url: string | null) => <Photo name={name} url={url} width={56} height={56} className="size-14" photo="opacity-50" />

describe('Photo', () => {
  it('gives its place to the first letter of the name when it does not load, and tries another address', () => {
    const { container, rerender } = render(photo('plov', 'https://img.test/a.webp'))
    const image = () => container.querySelector('img')
    expect(image()).toHaveAttribute('src', 'https://img.test/a.webp')
    expect(image()).toHaveClass('size-14', 'opacity-50')

    fireEvent.error(image()!)
    expect(image()).toBeNull()
    expect(screen.getByText('P')).toHaveClass('size-14')
    expect(screen.getByText('P')).not.toHaveClass('opacity-50')

    rerender(photo('plov', 'https://img.test/b.webp'))
    expect(image()).toHaveAttribute('src', 'https://img.test/b.webp')
  })

  it('without a photo: the letter, and an icon for a name that is empty', () => {
    const { container, rerender } = render(photo(' osh', null))
    expect(screen.getByText('O')).toHaveAttribute('aria-hidden', 'true')
    rerender(photo('', null))
    expect(container.querySelector('svg')).toBeInTheDocument()
  })
})
