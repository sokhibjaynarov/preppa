import { afterEach, describe, expect, it } from 'vitest'
import { formatPeriod, money } from '../format.ts'
import { setLanguage, t } from '../i18n/index.ts'
import { keys, reportsPath } from './queries.ts'
import { tabOf } from './routes.ts'

describe('step 12 reports: data, route and texts', () => {
  afterEach(() => setLanguage(null))

  it("puts the reports under Ko'proq", () => {
    expect(tabOf({ name: 'reports' })).toBe('more')
  })

  it('asks for the granularity and the picked period; the key holds both', () => {
    expect(reportsPath('day', null)).toBe('/api/cook/reports?granularity=day')
    expect(reportsPath('week', '2026-11-23')).toBe('/api/cook/reports?granularity=week&anchor=2026-11-23')
    expect(keys.reports('week', '2026-11-23')).toEqual(['reports', 'week', '2026-11-23'])
    expect(keys.reports('day', null)).toEqual(['reports', 'day', null])
  })

  it('names a day, a week and a month in Uzbek', () => {
    setLanguage('uz')
    expect(formatPeriod('day', '2026-12-05', '2026-12-05')).toBe('5-dekabr')
    expect(formatPeriod('week', '2026-12-01', '2026-12-07')).toBe('1–7-dekabr')
    expect(formatPeriod('week', '2026-11-30', '2026-12-06')).toBe('30-noyabr – 6-dekabr')
    expect(formatPeriod('week', '2026-12-28', '2027-01-03')).toBe('28-dekabr – 3-yanvar')
    expect(formatPeriod('month', '2026-12-01', '2026-12-31')).toBe('dekabr 2026')
  })

  it('names a day, a week and a month in Russian', () => {
    setLanguage('ru')
    expect(formatPeriod('day', '2026-12-05', '2026-12-05')).toBe('5 декабря')
    expect(formatPeriod('week', '2026-12-01', '2026-12-07')).toBe('1–7 декабря')
    expect(formatPeriod('week', '2026-11-30', '2026-12-06')).toBe('30 ноября – 6 декабря')
    expect(formatPeriod('month', '2026-02-01', '2026-02-28')).toBe('февраль 2026')
  })

  it('names a day, a week and a month in English', () => {
    setLanguage('en')
    expect(formatPeriod('day', '2026-12-05', '2026-12-05')).toBe('Dec 5')
    expect(formatPeriod('week', '2026-12-01', '2026-12-07')).toBe('Dec 1–7')
    expect(formatPeriod('week', '2026-11-30', '2026-12-06')).toBe('Nov 30 – Dec 6')
    expect(formatPeriod('week', '2026-12-28', '2027-01-03')).toBe('Dec 28 – Jan 3')
    expect(formatPeriod('month', '2026-12-01', '2026-12-31')).toBe('December 2026')
  })

  it('shows a negative amount with a real minus, never clipped to zero', () => {
    expect(money(-10000)).toBe('−10 000')
    expect(money(-900)).toBe('−900')
    expect(money(0)).toBe('0')
    setLanguage('uz')
    expect(t('sum', { sum: money(-10000) })).toBe("−10 000 so'm")
  })

  it('has every report text in every language', () => {
    for (const language of ['uz', 'ru', 'en'] as const) {
      setLanguage(language)
      for (const key of ['reportsTitle', 'reportsSales', 'reportsNet', 'reportsUnpaid', 'reportsPersonal', 'reportsEmpty'] as const) {
        expect(t(key)).not.toBe(key)
      }
    }
  })
})
