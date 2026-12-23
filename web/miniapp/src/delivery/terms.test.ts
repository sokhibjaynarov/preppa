import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import { afterEach, describe, expect, it } from 'vitest'
import type { CustomerDeliveryTerms } from '../api/customerTypes.ts'
import type { DeliveryPoint } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { freeHint, kmBetween, quote, summaryLines } from './terms.ts'

type Vector = {
  name: string
  terms: Partial<Omit<CustomerDeliveryTerms, 'pickup'>> & { mode: CustomerDeliveryTerms['mode']; pickupEnabled?: boolean }
  request: { pickup?: boolean; distanceKm: number | null; subtotal: number; portions: number; manualFee?: number }
  expect: { kind: string; fee: number; freeBy?: string; customerPaysDriver?: boolean; taxi?: boolean }
}

type Distance = { name: string; from: DeliveryPoint; to: DeliveryPoint; km: number }

// The same cases as the server's DeliveryRulesTests: the cart and the cook's order form show what the order will cost.
const { cases: vectors, distances } = JSON.parse(readFileSync(join(import.meta.dirname, '../../../../tests/fixtures/delivery-quote.json'), 'utf8')) as {
  cases: Vector[]
  distances: Distance[]
}

function terms(overrides: Partial<CustomerDeliveryTerms> = {}): CustomerDeliveryTerms {
  return {
    mode: 'fixed',
    fixedFee: 0,
    baseFee: 0,
    perKmFee: 0,
    maxRadiusKm: null,
    freeFromSubtotal: null,
    freeFromPortions: null,
    freeWithinKm: null,
    pickup: null,
    ...overrides,
  }
}

afterEach(() => setLanguage('uz'))

describe('quote (shared vectors with DeliveryRules.Quote)', () => {
  it.each(vectors.map((vector) => [vector.name, vector] as const))('%s', (_, vector) => {
    const { pickupEnabled, ...rest } = vector.terms
    const result = quote(terms({ ...rest, pickup: pickupEnabled ? { text: 'Amir Temur 12', landmark: null, note: null, point: null } : null }), vector.request)
    expect(result.kind).toBe(vector.expect.kind)
    expect(result.fee).toBe(vector.expect.fee)
    expect(result.freeBy ?? undefined).toBe(vector.expect.freeBy)
    expect(result.customerPaysDriver).toBe(vector.expect.customerPaysDriver ?? false)
    if (vector.expect.taxi || result.kind === 'taxi') expect(result.taxi).toBe(true)
  })
})

describe('kmBetween (shared distances with DeliveryRules.DistanceKm)', () => {
  it.each(distances.map((distance) => [distance.name, distance] as const))('%s', (_, distance) => {
    expect(kmBetween(distance.from, distance.to)).toBe(distance.km)
  })
})

describe('summaryLines: the plain-language terms (cook preview and customer menu)', () => {
  it('distance with a radius, a portions condition and pickup', () => {
    expect(
      summaryLines(
        terms({ mode: 'distance', baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, freeFromPortions: 5, pickup: { text: 'Amir Temur 12', landmark: null, note: null, point: null } }),
      ),
    ).toEqual(["Yetkazish: 10 000 so'm + har km uchun 2 000 so'm.", '7 km gacha yetkazamiz.', '5 porsiyadan — yetkazish bepul.', "Olib ketish mumkin — bepul."])
  })

  it('free, fixed and taxi, with the conditions joined by "yoki"', () => {
    expect(summaryLines(terms({ mode: 'free' }))).toEqual(['Yetkazish bepul.'])
    expect(summaryLines(terms({ mode: 'fixed', fixedFee: 8000, freeFromSubtotal: 100000, freeWithinKm: 2 }))).toEqual([
      "Yetkazish: 8 000 so'm.",
      "100 000 so'mdan yoki 2 km ichida — yetkazish bepul.",
    ])
    expect(summaryLines(terms({ mode: 'taxi' }))).toEqual(["Yetkazish taksi narxida: haydovchiga o'zingiz to'laysiz."])
  })

  it('in Russian and English', () => {
    setLanguage('ru')
    expect(summaryLines(terms({ mode: 'fixed', fixedFee: 8000, freeFromPortions: 5 }))).toEqual(['Доставка: 8 000 сум.', 'От 5 порций — доставка бесплатно.'])
    setLanguage('en')
    expect(summaryLines(terms({ mode: 'taxi', pickup: { text: 'Amir Temur 12', landmark: null, note: null, point: null } }))).toEqual([
      'Delivery at the taxi fare: you pay the driver.',
      'Pickup available — free.',
    ])
  })

  it("an amount has the language's own currency", () => {
    const fixed = terms({ mode: 'fixed', fixedFee: 8000, freeFromSubtotal: 100000, freeWithinKm: 2 })
    const distance = terms({ mode: 'distance', baseFee: 10000, perKmFee: 2000 })
    setLanguage('ru')
    expect(summaryLines(fixed)).toEqual(['Доставка: 8 000 сум.', 'От 100 000 сум или в пределах 2 км — доставка бесплатно.'])
    expect(summaryLines(distance)).toEqual(['Доставка: 10 000 сум + 2 000 сум за каждый км.'])
    setLanguage('en')
    expect(summaryLines(fixed)).toEqual(['Delivery: 8,000 UZS.', 'From 100,000 UZS or within 2 km — free delivery.'])
    expect(summaryLines(distance)).toEqual(['Delivery: 10,000 UZS + 2,000 UZS per km.'])
  })
})

describe('freeHint: what is left to free delivery', () => {
  it('the nearest of the portions and subtotal conditions; none when met or without one', () => {
    const withBoth = terms({ mode: 'fixed', fixedFee: 8000, freeFromPortions: 5, freeFromSubtotal: 100000 })
    expect(freeHint(withBoth, 60000, 3)).toEqual({ portions: 2, sum: 40000, progress: 3, target: 5 })
    expect(freeHint(withBoth, 60000, 5)).toBeNull()
    expect(freeHint(terms({ mode: 'fixed', fixedFee: 8000 }), 60000, 3)).toBeNull()
    expect(freeHint(terms({ mode: 'fixed', fixedFee: 8000, freeFromSubtotal: 100000 }), 60000, 3)).toEqual({ portions: null, sum: 40000, progress: 60000, target: 100000 })
    expect(freeHint(terms({ mode: 'free', freeFromPortions: 5 }), 0, 1)).toBeNull()
  })
})
