import { describe, expect, it } from 'vitest'
import { moneyDigits, parseMoney } from './money.ts'

describe('parseMoney', () => {
  it.each(['99000', '99 000', '99.000', '99,000', "99'000", '99\u2019000', '99\u00a0000', '99\u202f000'])(
    'reads %j as 99000',
    (text) => {
      expect(parseMoney(text)).toBe(99_000)
    },
  )

  it('has no value for an empty field and keeps digits only', () => {
    expect(parseMoney('')).toBeUndefined()
    expect(moneyDigits("-5 000 so'm")).toBe('5000')
  })
})
