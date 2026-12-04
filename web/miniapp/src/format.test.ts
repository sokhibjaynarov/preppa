import { describe, expect, it } from 'vitest'
import { addDays, countdown, date, money, tashkentInstant, tashkentToday, time } from './format.ts'

describe('format', () => {
  it('groups so\'m by thousands with spaces', () => {
    expect(money(30000)).toBe('30 000')
    expect(money(1250000)).toBe('1 250 000')
    expect(money(900)).toBe('900')
  })

  it('shows instants as Tashkent wall time (UTC+5)', () => {
    expect(time('2026-12-04T06:00:00Z')).toBe('11:00')
    expect(time('2026-12-04T19:30:00+00:00')).toBe('00:30')
  })

  it('knows the Tashkent date across UTC midnight', () => {
    expect(tashkentToday(new Date('2026-12-03T19:00:00Z'))).toBe('2026-12-04')
    expect(tashkentToday(new Date('2026-12-03T18:59:59Z'))).toBe('2026-12-03')
  })

  it('formats and moves dates', () => {
    expect(date('2026-12-04')).toBe('04.12.2026')
    expect(addDays('2026-12-31', 1)).toBe('2027-01-01')
    expect(tashkentInstant('2026-12-04', '08:00')).toBe('2026-12-04T08:00:00+05:00')
  })

  it('counts down to the deadline and stops at zero', () => {
    const now = Date.parse('2026-12-04T05:00:00Z')
    expect(countdown('2026-12-04T06:05:09Z', now)).toBe('1:05:09')
    expect(countdown('2026-12-04T05:04:09Z', now)).toBe('4:09')
    expect(countdown('2026-12-04T05:00:00Z', now)).toBeNull()
  })
})
