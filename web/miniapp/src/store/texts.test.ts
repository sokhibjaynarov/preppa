import { expect, it } from 'vitest'
import { storeTexts } from './texts.ts'

// The rules of the Mini App's dictionaries (i18n/*.test.ts), which do not read this one.
const sources = import.meta.glob<string>(['./*.ts', './*.tsx', '!./*.test.*', '!./texts.ts'], { query: '?raw', import: 'default', eager: true })
const { uz, ru, en } = storeTexts

it('is translated, with the same places to fill in', () => {
  const places = (text: string) => [...text.matchAll(/\{\w+\}/g)].map((match) => match[0]).sort()
  for (const key of Object.keys(uz) as (keyof typeof uz)[]) {
    expect(places(ru[key]), key).toEqual(places(uz[key]))
    expect(places(en[key]), key).toEqual(places(uz[key]))
    expect(ru[key], key).not.toBe(uz[key])
    expect(en[key], key).not.toBe(uz[key])
  }
})

it('keeps the words the platform does not use out', () => {
  for (const text of [uz, ru, en].flatMap((texts) => Object.values(texts))) {
    expect(text).not.toMatch(/ofis|офис|office|qarz|nasiya|долг|debt|credit|loan|owe|so'm|сум|UZS|[‘’]/i)
  }
  expect(Object.values(en).join()).not.toMatch(/[А-Яа-яЁё]/)
})

it('has no text that nothing shows', () => {
  const code = Object.values(sources).join('\n')
  expect(Object.keys(uz).filter((key) => !code.includes(`s('${key}'`))).toEqual([])
})
