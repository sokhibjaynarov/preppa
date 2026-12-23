import { locale, t } from '../i18n/index.ts'
import { currentLanguage } from '../i18n/language.ts'
import { UZ_MONTHS, UZ_MONTHS_SHORT } from './uzNames.ts'

const TASHKENT = 'Asia/Tashkent'
/** Thin (narrow no-break) space between digit groups: "3 480 000". */
const GROUP_SEPARATOR = ' '
const EMPTY = '—'

/** English groups digits the en-US way: "3,480,000". */
const ENGLISH_GROUP_SEPARATOR = ','

/** Whole number with thin grouping: 3480000 → "3 480 000" (English: "3,480,000"). */
export function formatNumber(value: number): string {
  const separator = currentLanguage() === 'en' ? ENGLISH_GROUP_SEPARATOR : GROUP_SEPARATOR
  const digits = String(Math.trunc(Math.abs(value))).replace(/\B(?=(\d{3})+(?!\d))/g, separator)
  return value < 0 ? `−${digits}` : digits
}

/** A mean, with one decimal as the language writes it: "8,1" (Uzbek, Russian), "8.1" (English). */
export function formatAverage(value: number): string {
  const text = value.toFixed(1)
  return currentLanguage() === 'en' ? text : text.replace('.', ',')
}

/** Whole so'm: 3480000 → "3 480 000 so‘m" (English: "3,480,000 UZS"). */
export function formatMoney(value: number): string {
  return t('common.money', { amount: formatNumber(value) })
}

type DateParts = { year: number; month: number; day: number; hour: number; minute: number }

/** Numeric date parts of `date` in `timeZone` ('en-US' locale data exists in every browser). */
function partsOf(date: Date, timeZone: string): DateParts {
  const parts = new Intl.DateTimeFormat('en-US', {
    timeZone,
    year: 'numeric',
    month: 'numeric',
    day: 'numeric',
    hour: 'numeric',
    minute: 'numeric',
    hourCycle: 'h23',
  }).formatToParts(date)
  const part = (type: Intl.DateTimeFormatPartTypes) => Number(parts.find((p) => p.type === type)?.value ?? 0)
  return { year: part('year'), month: part('month'), day: part('day'), hour: part('hour'), minute: part('minute') }
}

function isUzbek(): boolean {
  return locale().startsWith('uz')
}

/** "2-dekabr, 2026". Chrome ships no Uzbek locale data, so Uzbek dates are never formatted by `Intl`. */
function uzbekDate({ year, month, day }: DateParts): string {
  return `${day}-${UZ_MONTHS[month - 1]}, ${year}`
}

const twoDigits = (value: number) => String(value).padStart(2, '0')

/** An instant (ISO with offset) as a Tashkent date and time: "2-dekabr, 2026, 14:30". */
export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return EMPTY
  if (isUzbek()) {
    const parts = partsOf(new Date(iso), TASHKENT)
    return `${uzbekDate(parts)}, ${twoDigits(parts.hour)}:${twoDigits(parts.minute)}`
  }
  return new Intl.DateTimeFormat(locale(), {
    timeZone: TASHKENT,
    day: 'numeric',
    month: 'long',
    year: 'numeric',
    hour: '2-digit',
    minute: '2-digit',
    // Tashkent business hours read in 24 h in every language ("14:05", not "02:05 PM").
    hourCycle: 'h23',
  }).format(new Date(iso))
}

/** An instant as its Tashkent calendar date: "2-dekabr, 2026". */
export function formatInstantDate(iso: string | null | undefined): string {
  if (!iso) return EMPTY
  return longDate(new Date(iso), TASHKENT)
}

/** A calendar date (`yyyy-MM-dd`, already a Tashkent day): "2-dekabr, 2026". */
export function formatDate(date: string): string {
  return longDate(new Date(`${date}T00:00:00Z`), 'UTC')
}

function longDate(date: Date, timeZone: string): string {
  if (isUzbek()) return uzbekDate(partsOf(date, timeZone))
  return new Intl.DateTimeFormat(locale(), { timeZone, day: 'numeric', month: 'long', year: 'numeric' }).format(date)
}

/** A month (`yyyy-MM-dd` of any day in it, or `yyyy-MM`): "noyabr 2026". */
export function formatMonth(date: string): string {
  const value = new Date(`${date.slice(0, 7)}-01T00:00:00Z`)
  if (isUzbek()) {
    const { year, month } = partsOf(value, 'UTC')
    return `${UZ_MONTHS[month - 1]} ${year}`
  }
  return new Intl.DateTimeFormat(locale(), { timeZone: 'UTC', month: 'long', year: 'numeric' }).format(value)
}

/** A calendar date for a chart axis: "2-dek". */
export function formatShortDate(date: string): string {
  const value = new Date(`${date}T00:00:00Z`)
  if (isUzbek()) {
    const { month, day } = partsOf(value, 'UTC')
    return `${day}-${UZ_MONTHS_SHORT[month - 1]}`
  }
  return new Intl.DateTimeFormat(locale(), { timeZone: 'UTC', day: 'numeric', month: 'short' }).format(value)
}

export function orDash(value: string | null | undefined): string {
  return value === null || value === undefined || value.trim() === '' ? EMPTY : value
}
