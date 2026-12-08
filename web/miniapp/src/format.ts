import { currentLanguage } from './i18n/index.ts'

// Display formatting. Business time is Asia/Tashkent (UTC+5 all year); instants come from the API in UTC.

const TASHKENT_OFFSET_MS = 5 * 60 * 60 * 1000

/**
 * 30000 → "30 000" ("30,000" in English, en-US grouping); a negative amount (a refund day) keeps its sign as a real
 * minus: −10000 → "−10 000". Grouped by hand: Chrome has no Uzbek ICU data for `Intl`.
 */
export function money(value: number): string {
  const whole = Math.trunc(value)
  const separator = currentLanguage() === 'en' ? ',' : ' '
  const digits = Math.abs(whole)
    .toString()
    .replace(/\B(?=(\d{3})+(?!\d))/g, separator)
  return whole < 0 ? `\u2212${digits}` : digits
}

function tashkent(instant: string | Date): Date {
  const ms = typeof instant === 'string' ? Date.parse(instant) : instant.getTime()
  return new Date(ms + TASHKENT_OFFSET_MS)
}

const pad = (value: number) => value.toString().padStart(2, '0')

/** An instant as Tashkent wall time, "HH:mm". */
export function time(instant: string | Date): string {
  const local = tashkent(instant)
  return `${pad(local.getUTCHours())}:${pad(local.getUTCMinutes())}`
}

/** "2026-12-04" → "04.12.2026". */
export function date(isoDate: string): string {
  const [y, m, d] = isoDate.split('-')
  return `${d}.${m}.${y}`
}

/** An instant as Tashkent date and wall time, "08.12.2026 11:26". */
export function dateTime(instant: string | Date): string {
  return `${date(tashkentToday(typeof instant === 'string' ? new Date(instant) : instant))} ${time(instant)}`
}

/** Today's Tashkent date, "yyyy-MM-dd". */
export function tashkentToday(now: Date = new Date()): string {
  const local = tashkent(now)
  return `${local.getUTCFullYear()}-${pad(local.getUTCMonth() + 1)}-${pad(local.getUTCDate())}`
}

/** `days` after an ISO date. */
export function addDays(isoDate: string, days: number): string {
  const value = new Date(`${isoDate}T00:00:00Z`)
  value.setUTCDate(value.getUTCDate() + days)
  return value.toISOString().slice(0, 10)
}

/** A Tashkent wall time on a date as an ISO instant with offset, e.g. "2026-12-04T08:00:00+05:00". */
export function tashkentInstant(isoDate: string, hhmm: string): string {
  return `${isoDate}T${hhmm}:00+05:00`
}

/** Remaining time until `instant`, "1:05:09" / "4:09"; null when it has passed. */
export function countdown(instant: string, now: number = Date.now()): string | null {
  const left = Math.floor((Date.parse(instant) - now) / 1000)
  if (left <= 0) return null
  const h = Math.floor(left / 3600)
  const m = Math.floor((left % 3600) / 60)
  const s = left % 60
  return h > 0 ? `${h}:${pad(m)}:${pad(s)}` : `${m}:${pad(s)}`
}

const monthsUz = ['yanvar', 'fevral', 'mart', 'aprel', 'may', 'iyun', 'iyul', 'avgust', 'sentabr', 'oktabr', 'noyabr', 'dekabr']
/** Russian months after a day number ("5 декабря"). */
const monthsRuOf = ['января', 'февраля', 'марта', 'апреля', 'мая', 'июня', 'июля', 'августа', 'сентября', 'октября', 'ноября', 'декабря']
/** Russian months on their own ("декабрь 2026"). */
const monthsRu = ['январь', 'февраль', 'март', 'апрель', 'май', 'июнь', 'июль', 'август', 'сентябрь', 'октябрь', 'ноябрь', 'декабрь']

/** English months: short after or before a day ("Dec 5"), full on their own ("December 2026"). */
const monthsEnShort = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
const monthsEn = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December']

function parts(isoDate: string) {
  const [y, m, d] = isoDate.split('-').map(Number) as [number, number, number]
  return { year: y, month: m - 1, day: d }
}

/**
 * A report period in words: a day "5-dekabr" / "5 декабря" / "Dec 5", a week "1–7-dekabr" / "1–7 декабря" /
 * "Dec 1–7" (across months "30-noyabr – 6-dekabr", "Nov 30 – Dec 6"), a month "dekabr 2026" / "декабрь 2026" /
 * "December 2026".
 */
export function formatPeriod(granularity: 'day' | 'week' | 'month', start: string, end: string): string {
  const language = currentLanguage()
  const from = parts(start)
  const to = parts(end)
  if (language === 'en') {
    const dayOf = (value: { day: number; month: number }) => `${monthsEnShort[value.month]} ${value.day}`
    if (granularity === 'month') return `${monthsEn[from.month]} ${from.year}`
    if (granularity === 'day' || start === end) return dayOf(from)
    if (from.month === to.month) return `${dayOf(from)}–${to.day}`
    return `${dayOf(from)} – ${dayOf(to)}`
  }
  const ru = language === 'ru'
  const dayOf = (value: { day: number; month: number }) => (ru ? `${value.day} ${monthsRuOf[value.month]}` : `${value.day}-${monthsUz[value.month]}`)
  if (granularity === 'month') return `${(ru ? monthsRu : monthsUz)[from.month]} ${from.year}`
  if (granularity === 'day' || start === end) return dayOf(from)
  if (from.month === to.month) return `${from.day}–${dayOf(to)}`
  return `${dayOf(from)} – ${dayOf(to)}`
}
