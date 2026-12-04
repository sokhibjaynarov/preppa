// Display formatting. Business time is Asia/Tashkent (UTC+5 all year); instants come from the API in UTC.

const TASHKENT_OFFSET_MS = 5 * 60 * 60 * 1000

/** 30000 → "30 000". */
export function money(value: number): string {
  return Math.trunc(value)
    .toString()
    .replace(/\B(?=(\d{3})+(?!\d))/g, ' ')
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
