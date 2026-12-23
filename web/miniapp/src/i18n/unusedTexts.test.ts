import { expect, it } from 'vitest'
import { uz } from './uz.ts'

const sources = import.meta.glob<string>(
  ['/src/**/*.{ts,tsx}', '!/src/**/*.test.{ts,tsx}', '!/src/i18n/{uz,ru,en}.ts', '!/src/test/**'],
  { query: '?raw', import: 'default', eager: true },
)

// Everybody downloads every text, in three languages: one that no screen shows any more goes out with its screen.
// Texts of refusals (`code_…`) are compared with the API's codes in ErrorCodeTranslationsTests.
it('has no text that nothing shows', () => {
  const code = Object.values(sources).join('\n')
  const named = new Set([...code.matchAll(/['"`](\w+)['"`]/g)].map((match) => match[1]!))
  // Keys put together from a beginning and a value: `status_${status}`.
  const beginnings = [...new Set([...code.matchAll(/`([A-Za-z]+_|day)\$\{/g)].map((match) => match[1]!))]
  expect(beginnings).toContain('code_')

  expect(Object.keys(uz).filter((key) => !named.has(key) && !beginnings.some((beginning) => key.startsWith(beginning)))).toEqual([])
})
