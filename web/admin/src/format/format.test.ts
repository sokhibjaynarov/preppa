import { afterEach, describe, expect, it, vi } from 'vitest'
import { formatDate, formatDateTime, formatInstantDate, formatMonth, formatShortDate } from './format.ts'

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
