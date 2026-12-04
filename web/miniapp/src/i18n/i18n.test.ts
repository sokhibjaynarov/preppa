import { describe, expect, it } from 'vitest'
import { t } from './index.ts'
import { ru } from './ru.ts'
import { uz } from './uz.ts'

describe('i18n', () => {
  it('has every Uzbek key in Russian and nothing extra', () => {
    expect(Object.keys(ru).sort()).toEqual(Object.keys(uz).sort())
  })

  it('has no empty texts', () => {
    for (const dictionary of [uz, ru]) {
      for (const [key, value] of Object.entries(dictionary)) {
        expect(value.trim(), key).not.toBe('')
      }
    }
  })

  it('keeps the same placeholders in both languages', () => {
    const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort()
    for (const key of Object.keys(uz) as (keyof typeof uz)[]) {
      expect(placeholders(ru[key]), key).toEqual(placeholders(uz[key]))
    }
  })

  it('fills placeholders', () => {
    expect(t('ordersCount', { count: '3' })).toBe('Buyurtmalar: 3')
  })
})
