import { describe, expect, it } from 'vitest'
import { recentPeriods } from './periods.ts'

describe('recentPeriods', () => {
  it('starts at the previous Tashkent month', () => {
    // 19:30 UTC on 30 November is 00:30 on 1 December in Tashkent: November is billable.
    expect(recentPeriods(new Date('2026-11-30T19:30:00Z'), 3)).toEqual(['2026-11', '2026-10', '2026-09'])
    expect(recentPeriods(new Date('2026-11-30T18:30:00Z'), 2)).toEqual(['2026-10', '2026-09'])
    expect(recentPeriods(new Date('2026-01-15T00:00:00Z'), 2)).toEqual(['2025-12', '2025-11'])
  })
})
