import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { doneChecklist } from '../test/fixtures.ts'
import { StartCard } from './StartCard.tsx'

describe('StartCard', () => {
  it('folds the setup checklist into one card with the next step, and opens it on tap', async () => {
    render(<StartCard start={{ ...doneChecklist, groups: 0, menuCreated: false }} />)

    const toggle = screen.getByRole('button', { name: /Sozlashni tugating/ })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    expect(toggle).toHaveTextContent('Keyingi qadam: Guruh ulangan')
    expect(toggle).toHaveTextContent('5/7')
    expect(screen.queryByText('Bot tayyor')).not.toBeInTheDocument()

    await userEvent.setup().click(toggle)

    expect(toggle).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByText('Bot tayyor').closest('li')).toHaveAttribute('data-done', 'true')
    expect(screen.getByText('Guruh ulangan').closest('li')).toHaveAttribute('data-done', 'false')
  })

  it('is a region named "Boshlash"', () => {
    render(<StartCard start={{ ...doneChecklist, dishes: 0 }} />)
    expect(screen.getByRole('region', { name: 'Boshlash' })).toBeInTheDocument()
  })

  it('disappears once everything is set up', () => {
    const { container } = render(<StartCard start={doneChecklist} />)
    expect(container).toBeEmptyDOMElement()
  })
})
