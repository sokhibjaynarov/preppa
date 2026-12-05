/** The last 12 billed months (`yyyy-MM`), newest first: the invoice for a month is made on the next month's 1st. */
export function recentPeriods(now: Date = new Date(), count = 12): string[] {
  // Tashkent is UTC+5 all year.
  const tashkent = new Date(now.getTime() + 5 * 3_600_000)
  return Array.from({ length: count }, (_, back) => {
    const date = new Date(Date.UTC(tashkent.getUTCFullYear(), tashkent.getUTCMonth() - 1 - back, 1))
    return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`
  })
}
