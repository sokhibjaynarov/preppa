import { describe, expect, it } from 'vitest'
import { en } from './en.ts'
import { ru } from './ru.ts'
import { uz } from './uz.ts'

// SPEC "Manzillar va xarita": the single notion is "manzil" (address); "ofis" stays only in the landing's example.
const officeWord = /ofis|офис|office/i

describe('Mini App texts', () => {
  it('never say "ofis" or "office" (uz, ru, en): neither in a text nor in a key', () => {
    for (const dictionary of [uz, ru, en]) {
      for (const [key, value] of Object.entries(dictionary)) {
        expect(key, key).not.toMatch(officeWord)
        expect(value, key).not.toMatch(officeWord)
      }
    }
  })
})
