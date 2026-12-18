import { describe, expect, it } from 'vitest'
import { ru } from './ru.ts'
import { uz } from './uz.ts'

// Technical terms and brand names that read the same in Russian. Any other identical pair is an untranslated text.
const sameInRussian = new Set<string>([
  'app.title',
  'nav.hangfire',
  'kpi.mrr',
  'chart.gmv',
  'cook.telegram',
  'activity.gmv',
  'activity.col.gmv',
  'invoices.breakdown',
  'method.click',
  'method.payme',
  'method.uzum',
  'method.alif',
  'method.paylov',
  'method.uzqr',
  'invoice.actionsFor',
  'bot.username',
  'bot.mainWebApp',
  'bot.webhook',
  'botStep.webhook',
  'adminUsers.col.username',
])

describe('admin Russian texts', () => {
  it('has the same keys as Uzbek, all strings', () => {
    expect(Object.keys(ru).sort()).toEqual(Object.keys(uz).sort())
    for (const dictionary of [uz, ru]) {
      for (const [key, value] of Object.entries(dictionary)) expect(typeof value, key).toBe('string')
    }
  })

  it('translates every text, except the allow-listed names', () => {
    const keys = Object.keys(uz) as (keyof typeof uz)[]
    expect(keys.filter((key) => uz[key] === ru[key] && !sameInRussian.has(key))).toEqual([])
  })

  // "ещё 1 заказа", "от 1 заказов": a Russian noun after a count needs a different form for 1, 2–4 and 5+, so the
  // caption goes before the number ("Заказов: 5") or a unit that never changes follows it ("5 шт.", "5 сум").
  it('puts no declinable Russian noun right after a count', () => {
    const nounAfterCount = /\{(count|left|orders|customers|threshold|qty|days)\}\s+(?!сум|шт\.|мин\.?|дн\.|этаж)[а-яё(]/i
    expect(Object.entries(ru).filter(([, text]) => nounAfterCount.test(text)).map(([key]) => key)).toEqual([])
  })

  it('keeps every allow-listed key identical (a stale entry is removed)', () => {
    for (const key of sameInRussian) expect(ru[key as keyof typeof ru], key).toBe(uz[key as keyof typeof uz])
  })
})
