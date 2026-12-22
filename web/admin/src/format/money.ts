/**
 * Money fields take whole so'm. Spaces, dots, commas and apostrophes are thousands separators whatever the panel's
 * language ("99.000" is 99000), and anything else that is not a digit is dropped.
 */
export function moneyDigits(text: string): string {
  return text.replace(/\D/g, '')
}

/** undefined for an empty field: never silently 0. */
export function parseMoney(text: string): number | undefined {
  const digits = moneyDigits(text)
  return digits === '' ? undefined : Number(digits)
}
