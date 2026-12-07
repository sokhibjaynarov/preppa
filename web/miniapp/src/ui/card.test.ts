import { describe, expect, it } from 'vitest'
import { cardDigits, cardProblem, formatCard, passesLuhn } from './card.ts'

describe('card number', () => {
  it('keeps digits only, at most 16, and groups them by four', () => {
    expect(cardDigits('8600-0000 0000 0007 99')).toBe('8600000000000007')
    expect(formatCard('8600000000000007')).toBe('8600 0000 0000 0007')
    expect(formatCard('86001')).toBe('8600 1')
    expect(formatCard('8600')).toBe('8600')
    expect(formatCard('')).toBe('')
  })

  it('passes the Luhn check only for a valid number', () => {
    expect(passesLuhn('8600000000000007')).toBe(true)
    expect(passesLuhn('8600123456789012')).toBe(true)
    expect(passesLuhn('8600000000000008')).toBe(false)
    expect(passesLuhn('')).toBe(false)
  })

  it('names what is wrong: nothing when empty or valid, short, or a typo', () => {
    expect(cardProblem('')).toBeNull()
    expect(cardProblem('8600 0000 0000 0007')).toBeNull()
    expect(cardProblem('8600 0000')).toBe('cardIncomplete')
    expect(cardProblem('8600 0000 0000 0008')).toBe('cardLuhn')
  })
})
