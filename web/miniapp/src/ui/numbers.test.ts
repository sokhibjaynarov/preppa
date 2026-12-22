import { describe, expect, it } from 'vitest'
import { toNumber } from './helpers.ts'

describe('toNumber (whole numbers as people type them)', () => {
  it.each([
    ['25000', 25000],
    ['25 000', 25000],
    ['25\u00a0000', 25000],
    ['25.000', 25000],
    ['25,000', 25000],
    ["25'000", 25000],
    ['25’000', 25000],
    ['1.250.000', 1250000],
    ['0', 0],
  ])('reads %j as %d', (text, value) => expect(toNumber(text)).toBe(value))

  it('is null for an empty field, never 0', () => {
    expect(toNumber('')).toBeNull()
    expect(toNumber('  ')).toBeNull()
  })

  // The courier page refuses a negative amount on the server: the minus must survive.
  it('keeps a minus sign', () => expect(toNumber('-5 000')).toBe(-5000))

  it('is NaN for anything else', () => {
    for (const text of ['abc', '25000 so', '1e5', '0x10', '5-', '.', '-']) expect(toNumber(text), text).toBeNaN()
  })
})
