import { t } from '../i18n/index.ts'
import type { IsoDate } from '../routing/urlValues.ts'

const DAY = 86_400_000

/**
 * What to say under "Sanagacha" about a range the server would refuse; undefined for a range that is right or still
 * open on one side. `maxDays` counts both ends, as the server does.
 */
export function dateRangeError(from: IsoDate | undefined, to: IsoDate | undefined, maxDays?: number): string | undefined {
  if (from === undefined || to === undefined) return undefined
  if (from > to) return t('common.range.order')
  const days = (Date.parse(to) - Date.parse(from)) / DAY + 1
  return maxDays !== undefined && days > maxDays ? t('common.range.tooLong', { days: maxDays }) : undefined
}
