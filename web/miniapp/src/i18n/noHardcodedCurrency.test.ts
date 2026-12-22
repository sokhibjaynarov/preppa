import { describe, expect, it } from 'vitest'
import { en } from './en.ts'
import { ru } from './ru.ts'
import { uz } from './uz.ts'

// The currency name comes from the i18n files: a literal in a component stays Uzbek in the Russian UI.
const currencyWord = /so'm|soʻm|so‘m|so’m|сум|\bUZS\b/i

const sources = import.meta.glob<string>(
  ['/src/**/*.{ts,tsx}', '!/src/**/*.test.{ts,tsx}', '!/src/i18n/**'],
  { query: '?raw', import: 'default', eager: true },
)

const withoutComments = (code: string) => code.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:'"`])\/\/.*$/gm, '$1')

describe('currency name', () => {
  it('finds the component sources', () => {
    expect(Object.keys(sources).length).toBeGreaterThan(20)
  })

  it('is never a literal in a component (it comes from i18n)', () => {
    const offenders = Object.entries(sources)
      .filter(([, code]) => currencyWord.test(withoutComments(code)))
      .map(([file]) => file)
    expect(offenders).toEqual([])
  })

  // In a dictionary another language's word is a piece left untranslated ("Delivery: 5,000 so'm").
  it.each([
    ['Uzbek', uz, "so'm"],
    ['Russian', ru, 'сум'],
    ['English', en, 'UZS'],
  ])('is the same one word in every %s text', (_, dictionary, own) => {
    expect(dictionary.sum).toBe(`{sum} ${own}`)
    // "сумма" is another word.
    const words = (text: string) => text.match(/so['ʻ‘’`]m|сум(?![а-яё])|\bUZS\b/gi) ?? []
    const offenders = Object.entries(dictionary)
      .filter(([, text]) => words(text).some((word) => word !== own))
      .map(([key]) => key)
    expect(offenders).toEqual([])
  })
})
