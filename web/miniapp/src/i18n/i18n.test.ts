import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { errorText } from '../ui/helpers.ts'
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

  // A stat label sits under any number ("1", "23"): in Russian a genitive plural ("1 заказов") reads wrong.
  it('labels Russian stats with captions that fit any number', () => {
    expect(ru.statOrders).toBe('Заказы')
    expect(ru.statTotal).toBe('Итого, сум')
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
