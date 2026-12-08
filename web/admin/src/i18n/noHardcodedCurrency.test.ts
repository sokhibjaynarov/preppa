import { describe, expect, it } from 'vitest'

// The currency name comes from the i18n files: a literal in a component stays Uzbek in the Russian UI.
const currencyWord = /so'm|soʻm|so‘m|so’m|сум/i
// English: "72,000 UZS" (the code is upper case only, so identifiers are not caught).
const currencyCode = /\bUZS\b/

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
      .filter(([, code]) => currencyWord.test(withoutComments(code)) || currencyCode.test(withoutComments(code)))
      .map(([file]) => file)
    expect(offenders).toEqual([])
  })
})
