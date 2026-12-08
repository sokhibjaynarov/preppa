import { describe, expect, it } from 'vitest'
import { ru } from './ru.ts'
import { uz } from './uz.ts'

// Owner, 2026-12-07: no cook sells on credit. There is no "nasiya" and no "qarz": what is still to pay is "to'lanmagan".
const debtWord = /qarz|nasiya|долг|кредит/i

describe('Mini App texts', () => {
  it('never speak of debt or credit (uz, ru)', () => {
    for (const dictionary of [uz, ru]) {
      for (const [key, value] of Object.entries(dictionary)) {
        expect(value, key).not.toMatch(debtWord)
      }
    }
  })
})
