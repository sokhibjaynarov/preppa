import { expect, it } from 'vitest'
import { urlDate } from './urlValues.ts'

it('takes only a day of the calendar from the address', () => {
  expect(urlDate('2026-02-28')).toBe('2026-02-28')
  expect(urlDate('2028-02-29')).toBe('2028-02-29')
  // Chrome reads this one as 3 March: the list would be asked for a day that nobody wrote.
  expect(urlDate('2026-02-31')).toBeUndefined()
  expect(urlDate('2026-13-01')).toBeUndefined()
  expect(urlDate('2026-2-1')).toBeUndefined()
  expect(urlDate(null)).toBeUndefined()
})
