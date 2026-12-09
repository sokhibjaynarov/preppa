import { addDays, formatPeriod } from '../format.ts'
import { t } from '../i18n/index.ts'

/** "Bugun" / "Ertaga" / "Kecha" around `today` (the server's Tashkent date), else the day in words ("8-dekabr"). */
export function menuDayLabel(day: string, today: string): string {
  if (day === today) return t('dayToday')
  if (day === addDays(today, 1)) return t('dayTomorrow')
  if (day === addDays(today, -1)) return t('dayYesterday')
  return formatPeriod('day', day, day)
}
