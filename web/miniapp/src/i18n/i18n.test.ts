import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { errorText } from '../ui/helpers.ts'
import { t } from './index.ts'
import { en } from './en.ts'
import { ru } from './ru.ts'
import { uz } from './uz.ts'

// Quantity suffix of a dish ("2 x"), the language switcher's own names ("O'z", "Рус" read the same in both), and a
// set's "name: count" / "name: composition" lines (step 17).
const sameInRussian = new Set<string>([
  'dishQty',
  'kitchenSource',
  'packingSet',
  'lang_uz',
  'lang_ru',
  'lang_en',
  'languageNameUz',
  'languageNameRu',
  'languageNameEn',
])

// The same in English (step 18): the formats without words, each language's own name, and the words English shares
// with Uzbek ("Limit", "Bot", "Set").
const sameInEnglish = new Set<string>([
  'itemLimit',
  'limitOf',
  'botTitle',
  'setPill',
  'custSetLine',
  'dishQty',
  'kitchenSource',
  'packingSet',
  'lang_uz',
  'lang_ru',
  'lang_en',
  'languageNameUz',
  'languageNameRu',
  'languageNameEn',
])

describe('i18n', () => {
  it('has every Uzbek key in Russian and nothing extra', () => {
    expect(Object.keys(ru).sort()).toEqual(Object.keys(uz).sort())
  })

  it('has every Uzbek key in English and nothing extra', () => {
    expect(Object.keys(en).sort()).toEqual(Object.keys(uz).sort())
  })

  it('names the "other" dish category in every language', () => {
    expect(uz.cat_other).toBe('Non va boshqa')
    expect(ru.cat_other).toBe('Хлеб и прочее')
    expect(en.cat_other).toBe('Bread and more')
  })

  it('names each language in its own language, the same in every dictionary', () => {
    for (const dictionary of [uz, ru, en]) {
      expect([dictionary.lang_uz, dictionary.lang_ru, dictionary.lang_en]).toEqual(["O'zbekcha", 'Русский', 'English'])
    }
  })

  it('has no empty texts', () => {
    for (const dictionary of [uz, ru, en]) {
      for (const [key, value] of Object.entries(dictionary)) {
        expect(value.trim(), key).not.toBe('')
      }
    }
  })

  // A Russian text equal to the Uzbek one is an untranslated gap, unless the key is a name that stays as it is.
  it('translates every text into Russian, except the allow-listed names', () => {
    const sameInBoth = (Object.keys(uz) as (keyof typeof uz)[]).filter((key) => uz[key] === ru[key] && !sameInRussian.has(key))
    expect(sameInBoth).toEqual([])
  })

  it('keeps every allow-listed key identical (a stale entry is removed)', () => {
    for (const key of sameInRussian) expect(ru[key as keyof typeof ru], key).toBe(uz[key as keyof typeof uz])
  })

  it('translates every text into English, except the allow-listed names', () => {
    const sameInBoth = (Object.keys(uz) as (keyof typeof uz)[]).filter((key) => uz[key] === en[key] && !sameInEnglish.has(key))
    expect(sameInBoth).toEqual([])
  })

  it('keeps every English allow-listed key identical (a stale entry is removed)', () => {
    for (const key of sameInEnglish) expect(en[key as keyof typeof en], key).toBe(uz[key as keyof typeof uz])
  })

  // Only the Russian language's own name ("Русский", "Рус") may be Cyrillic in the English texts.
  it('has no Cyrillic in English, except the Russian language name', () => {
    const cyrillic = Object.entries(en).filter(([key, text]) => /[\u0400-\u04FF]/.test(text) && key !== 'lang_ru' && key !== 'languageNameRu')
    expect(cyrillic.map(([key]) => key)).toEqual([])
  })

  it('keeps the same placeholders in every language', () => {
    const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort()
    for (const key of Object.keys(uz) as (keyof typeof uz)[]) {
      expect(placeholders(ru[key]), key).toEqual(placeholders(uz[key]))
      expect(placeholders(en[key]), key).toEqual(placeholders(uz[key]))
    }
  })

  // "1 orders": an English noun after a count needs a singular for 1, so the caption goes before the number
  // ("Orders: 5") or a unit that never changes follows it ("5 pcs", "5 UZS", "15 min").
  it('puts no countable English noun right after a count', () => {
    const nounAfterCount = /\{(count|left|orders|customers|threshold|qty|days|settled|partial|minutes)\}\s+(?!UZS|pcs|min\b|left\b|more\b)[a-z(]/i
    expect(Object.entries(en).filter(([, text]) => nounAfterCount.test(text)).map(([key]) => key)).toEqual([])
  })

  // A stat label sits under any number ("1", "23"): in Russian a genitive plural ("1 заказов") reads wrong.
  it('labels Russian stats with captions that fit any number', () => {
    expect(ru.statOrders).toBe('Заказы')
    expect(ru.statTotal).toBe('Итого, сум')
  })

  // "ещё 1 заказа", "от 1 заказов": a Russian noun after a count needs a different form for 1, 2–4 and 5+, so the
  // caption goes before the number ("Заказов: 5") or a unit that never changes follows it ("5 шт.", "5 сум").
  it('puts no declinable Russian noun right after a count', () => {
    const nounAfterCount = /\{(count|left|orders|customers|threshold|qty|days)\}\s+(?!сум|шт\.|мин\.?|дн\.|этаж)[а-яё(]/i
    expect(Object.entries(ru).filter(([, text]) => nounAfterCount.test(text)).map(([key]) => key)).toEqual([])
  })

  it('fills placeholders', () => {
    expect(t('ordersCount', { count: '3' })).toBe('Buyurtmalar: 3')
  })

  it('shows the text of a server error code', () => {
    expect(errorText(new ApiError(409, { code: 'not_open' }))).toBe('Menyu buyurtma qabul qilmayapti')
    expect(errorText(new ApiError(400, { code: 'too_large' }))).toBe('Rasm 10 MB dan katta')
    expect(errorText(new ApiError(409, { code: 'brand_new_code' }))).toBe("Xatolik yuz berdi. Qaytadan urinib ko'ring.")
  })
})
