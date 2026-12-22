import { UZ_MONTHS, UZ_MONTHS_SHORT, UZ_WEEKDAYS, UZ_WEEKDAYS_SHORT } from './uzNames.ts'

/*
 * Astryx's calendar takes its month title, weekday row and day labels from `Intl.DateTimeFormat` and offers no prop
 * for them. For Uzbek locales only, this puts our own names into what `Intl` returns, in the day-first order.
 */

type Formatter = typeof Intl.DateTimeFormat

const EN_WEEKDAYS = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat']

function isUzbek(locales: Intl.LocalesArgument): string | undefined {
  const first = String((Array.isArray(locales) ? locales[0] : locales) ?? '')
  return /^uz\b/i.test(first) ? first : undefined
}

function uzbekFormat(Base: Formatter, locale: string, options: Intl.DateTimeFormatOptions = {}) {
  // en-GB writes the day before the month, as Uzbek does.
  const base = new Base('en-GB', options)
  // The month and weekday of the same instant in the same zone, as numbers our tables can be indexed with.
  const index = new Base('en-US', { timeZone: options.timeZone, month: 'numeric', weekday: 'short' })

  function formatToParts(date?: Date | number): Intl.DateTimeFormatPart[] {
    const instant = date ?? Date.now()
    const found = index.formatToParts(instant)
    const month = Number(found.find((part) => part.type === 'month')?.value) - 1
    const weekday = EN_WEEKDAYS.indexOf(found.find((part) => part.type === 'weekday')?.value ?? '')
    return base.formatToParts(instant).map((part) => {
      if (part.type === 'month' && /\D/.test(part.value)) {
        return { type: part.type, value: (options.month === 'long' ? UZ_MONTHS : UZ_MONTHS_SHORT)[month] ?? part.value }
      }
      if (part.type === 'weekday') {
        return { type: part.type, value: (options.weekday === 'long' ? UZ_WEEKDAYS : UZ_WEEKDAYS_SHORT)[weekday] ?? part.value }
      }
      return part
    })
  }

  const format = (date?: Date | number) => formatToParts(date).map((part) => part.value).join('')
  return {
    format,
    formatToParts,
    formatRange: (from: Date | number, to: Date | number) => `${format(from)} – ${format(to)}`,
    formatRangeToParts: (from: Date | number, to: Date | number) => base.formatRangeToParts(from, to),
    resolvedOptions: () => ({ ...base.resolvedOptions(), locale }),
  }
}

export function withUzbekNames(Base: Formatter): Formatter {
  function DateTimeFormat(locales?: Intl.LocalesArgument, options?: Intl.DateTimeFormatOptions) {
    const uzbek = isUzbek(locales)
    return uzbek ? uzbekFormat(Base, uzbek, options) : new Base(locales as string | string[] | undefined, options)
  }
  DateTimeFormat.supportedLocalesOf = Base.supportedLocalesOf.bind(Base)
  DateTimeFormat.prototype = Base.prototype
  return DateTimeFormat as unknown as Formatter
}

let installed = false

export function installUzbekDates(): void {
  if (installed) return
  installed = true
  Intl.DateTimeFormat = withUzbekNames(Intl.DateTimeFormat)
}
