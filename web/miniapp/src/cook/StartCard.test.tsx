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
    expect(toggle).toHaveTextContent("Keyingi qadam: Botni Telegram guruhingizga qo'shing")
    expect(toggle).toHaveTextContent('6/8')
    expect(screen.queryByText('Bot tayyor')).not.toBeInTheDocument()

    await userEvent.setup().click(toggle)

    expect(toggle).toHaveAttribute('aria-expanded', 'true')
    expect(screen.getByText('Bot tayyor').closest('li')).toHaveAttribute('data-done', 'true')
    // A finished step is named by its state; an open one tells the cook what to do (not "Guruh ulangan" again).
    expect(screen.getByText("Botni Telegram guruhingizga qo'shing").closest('li')).toHaveAttribute('data-done', 'false')
    expect(screen.queryByText('Guruh ulangan')).not.toBeInTheDocument()
  })

  it('words every open step as an instruction, and says the Main Mini App is not the cook\'s job', async () => {
    render(<StartCard start={{ botReady: false, botUsername: null, mainMiniApp: false, groupLinkCreated: false, groups: 0, addresses: 0, dishes: 0, menuCreated: false, deliveryFeeSet: false }} />)
    await userEvent.setup().click(screen.getByRole('button', { name: /Sozlashni tugating/ }))
    const rows = screen.getAllByRole('listitem').map((row) => row.textContent)
    expect(rows).toHaveLength(8)
    for (const row of rows) expect(row).not.toMatch(/tayyor$|yoqilgan$|olingan$|ulangan$|qo'shilgan$|tuzilgan$/)
    expect(screen.getByText('Botda Mini App yoqilishini kuting').closest('li')).toHaveTextContent("platforma BotFather'da yoqadi")
  })

  it('asks for the delivery fee to a personal address (plan decision 5)', () => {
    render(<StartCard start={{ ...doneChecklist, deliveryFeeSet: false }} />)
    expect(screen.getByRole('button', { name: /Sozlashni tugating/ })).toHaveTextContent("Keyingi qadam: Shaxsiy manzilga yetkazish narxini kiriting")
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
