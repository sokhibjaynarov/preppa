import { afterEach, describe, expect, it, vi } from 'vitest'
import { setLanguage } from '../i18n/language.ts'
import { formatAverage, formatDate, formatDateTime, formatInstantDate, formatMoney, formatMonth, formatNumber, formatShortDate } from './format.ts'

// Chrome ships no Uzbek locale data (`Intl` gives "M12 2" there), while Node has it: Uzbek dates must come from our
// own month names, never from `Intl` with an Uzbek locale.
describe('Uzbek dates', () => {
  afterEach(() => vi.restoreAllMocks())

  function uzbekIntlCalls(): string[] {
    return spy.mock.calls
      .map(([locales]) => String(locales ?? ''))
      .filter((value) => value.toLowerCase().startsWith('uz'))
  }

  const spy = vi.spyOn(Intl, 'DateTimeFormat')

  it('formats calendar dates, instants and chart days in Tashkent time without Intl Uzbek data', () => {
    spy.mockClear()
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')

    expect(formatDate('2026-12-02')).toBe('2-dekabr, 2026')
    expect(formatShortDate('2026-01-05')).toBe('5-yan')
    // 19:30 UTC on 1 December is 00:30 on 2 December in Tashkent.
    expect(formatInstantDate('2026-12-01T19:30:00Z')).toBe('2-dekabr, 2026')
    expect(formatDateTime('2026-12-02T09:05:00Z')).toBe('2-dekabr, 2026, 14:05')
    expect(formatMonth('2026-11-01')).toBe('noyabr 2026')
    expect(formatMonth('2026-01')).toBe('yanvar 2026')
    expect(uzbekIntlCalls()).toEqual([])
  })

  it('keeps Intl for Russian', () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')

    expect(formatDate('2026-12-02')).toBe('2 декабря 2026 г.')
  })
})

describe('English', () => {
  afterEach(() => vi.restoreAllMocks())

  it('writes money as "72,000 UZS" with en-US grouping', () => {
    setLanguage('en')

    expect(formatMoney(72_000)).toBe('72,000 UZS')
    expect(formatMoney(3_480_000)).toBe('3,480,000 UZS')
    expect(formatNumber(-1_250)).toBe('−1,250')
    expect(formatMoney(500)).toBe('500 UZS')
  })

  it('formats dates through Intl en-US, in Tashkent time and 24 h', () => {
    setLanguage('en')

    expect(formatDate('2026-12-02')).toBe('December 2, 2026')
    expect(formatShortDate('2026-01-05')).toBe('Jan 5')
    expect(formatInstantDate('2026-12-01T19:30:00Z')).toBe('December 2, 2026')
    expect(formatDateTime('2026-12-02T09:05:00Z')).toMatch(/^December 2, 2026(,| at) 14:05$/)
    expect(formatMonth('2026-11-01')).toBe('November 2026')
  })

  it('writes a mean with a point, Uzbek and Russian with a comma', () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')
    expect(formatAverage(8.125)).toBe('8,1')
    expect(formatAverage(3)).toBe('3,0')
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')
    expect(formatAverage(8.125)).toBe('8,1')
    setLanguage('en')
    expect(formatAverage(8.125)).toBe('8.1')
  })

  it('keeps Uzbek and Russian money grouped with a thin space', () => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')
    expect(formatMoney(72_000)).toBe('72\u202f000 so‘m')
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')
    expect(formatMoney(72_000)).toBe('72\u202f000 сум')
  })
})
