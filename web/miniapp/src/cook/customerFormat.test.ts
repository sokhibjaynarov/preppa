import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { setLanguage } from '../i18n/index.ts'
import { initials, shortDate } from './customerFormat.ts'

describe('shortDate', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-12-09T10:30:00+05:00'))
  })
  afterEach(() => {
    vi.useRealTimers()
    setLanguage(null)
  })

  it('writes today and yesterday in words, other days as day and month', () => {
    expect(shortDate('2026-12-09')).toBe('bugun')
    expect(shortDate('2026-12-08')).toBe('kecha')
    expect(shortDate('2026-12-04')).toBe('4-dek')
    expect(shortDate('2026-11-27')).toBe('27-noy')
    expect(shortDate('2026-01-02')).toBe('2-yan')
  })

  it('keeps the date as a date where words would blur it', () => {
    expect(shortDate('2026-12-08', { words: false })).toBe('8-dek')
    expect(shortDate('2026-12-09', { words: false })).toBe('9-dek')
  })

  it('follows the display language', () => {
    setLanguage('ru')
    expect([shortDate('2026-12-09'), shortDate('2026-12-08'), shortDate('2026-12-04')]).toEqual(['сегодня', 'вчера', '4 дек'])
    setLanguage('en')
    expect([shortDate('2026-12-09'), shortDate('2026-12-08'), shortDate('2026-12-04')]).toEqual(['today', 'yesterday', 'Dec 4'])
  })

  it('takes "today" in Tashkent, not in UTC', () => {
    vi.setSystemTime(new Date('2026-12-09T20:30:00Z')) // 01:30 on the 10th in Tashkent
    expect(shortDate('2026-12-10')).toBe('bugun')
    expect(shortDate('2026-12-09')).toBe('kecha')
  })
})

describe('initials', () => {
  it('takes the first letters of up to two words', () => {
    expect(initials('Dilnoza Karimova')).toBe('DK')
    expect(initials('Nodira opa')).toBe('NO')
    expect(initials('Otabek')).toBe('O')
    expect(initials('  anvar   rahimov  tolib ')).toBe('AR')
    expect(initials("O'ktam")).toBe('O')
    expect(initials('')).toBe('')
  })
})
