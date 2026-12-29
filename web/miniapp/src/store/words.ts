import { formatPeriod, money, tashkentToday, time } from '../format.ts'
import { t } from '../i18n/index.ts'
import { s } from './texts.ts'

export const sum = (amount: number) => t('sum', { sum: money(amount) })

/** "Buyurtma 10:00 gacha"; with the date when it is not today's hour. */
export function deadlineText(deadlineAt: string, today: string): string {
  const day = tashkentToday(new Date(deadlineAt))
  return day === today ? s('orderBy', { time: time(deadlineAt) }) : s('orderByDay', { time: time(deadlineAt), date: formatPeriod('day', day, day) })
}
