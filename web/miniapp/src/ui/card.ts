/** The cook's payment card (step 16): 16 digits, shown and typed as 4-4-4-4. */
export const cardLength = 16

/** Digits only, at most 16 (pasted text with spaces, dashes or more digits is cut down). */
export function cardDigits(value: string): string {
  return value.replace(/\D/g, '').slice(0, cardLength)
}

/** "8600030000001234" → "8600 0300 0000 1234" (a partial number too). */
export function formatCard(value: string): string {
  return cardDigits(value).replace(/(\d{4})(?=\d)/g, '$1 ')
}

/** The Luhn check digit test that every Uzcard, Humo, Visa and Mastercard number passes. */
export function passesLuhn(digits: string): boolean {
  let sum = 0
  for (let index = 0; index < digits.length; index++) {
    let digit = Number(digits[digits.length - 1 - index])
    if (index % 2 === 1) {
      digit *= 2
      if (digit > 9) digit -= 9
    }
    sum += digit
  }
  return digits.length > 0 && sum % 10 === 0
}

/** Why the typed number cannot be saved; null: empty (no card) or valid. */
export function cardProblem(value: string): 'cardIncomplete' | 'cardLuhn' | null {
  const digits = cardDigits(value)
  if (digits.length === 0) return null
  if (digits.length < cardLength) return 'cardIncomplete'
  return passesLuhn(digits) ? null : 'cardLuhn'
}
