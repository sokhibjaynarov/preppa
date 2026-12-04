import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { List, Row, RowButton } from './list.tsx'

describe('List rows', () => {
  it('marks a checklist row done or not, and leaves a plain row unmarked', () => {
    render(
      <List>
        <Row done={false}>Guruh ulangan</Row>
        <Row done>Bot tayyor</Row>
        <Row>Oddiy</Row>
      </List>,
    )
    expect(screen.getByText('Guruh ulangan').closest('li')).toHaveAttribute('data-done', 'false')
    expect(screen.getByText('Bot tayyor').closest('li')).toHaveAttribute('data-done', 'true')
    expect(screen.getByText('Oddiy').closest('li')).not.toHaveAttribute('data-done')
  })

  it('says done or not done in text, since the check icon is hidden from screen readers', () => {
    render(
      <List>
        <Row done={false}>Guruh ulangan</Row>
        <Row done>Bot tayyor</Row>
        <Row>Oddiy</Row>
      </List>,
    )
    expect(screen.getByText('Bot tayyor').closest('li')).toHaveTextContent(/^Bajarildi: Bot tayyor$/)
    expect(screen.getByText('Guruh ulangan').closest('li')).toHaveTextContent(/^Bajarilmagan: Guruh ulangan$/)
    expect(screen.getByText('Oddiy').closest('li')).toHaveTextContent(/^Oddiy$/)
  })

  it('opens a row with one tap on the whole line', async () => {
    const onClick = vi.fn()
    render(
      <List>
        <RowButton title="Plov" subtitle="2-taom" end="30 000 so'm" onClick={onClick} />
      </List>,
    )
    const button = screen.getByRole('button', { name: /Plov/ })
    expect(button).toHaveTextContent("2-taom")
    expect(button).toHaveTextContent("30 000 so'm")
    await userEvent.setup().click(button)
    expect(onClick).toHaveBeenCalledOnce()
  })
})
