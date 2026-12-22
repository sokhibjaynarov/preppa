import { money } from '../format.ts'
import { t } from '../i18n/index.ts'

/*
 * What stops a form from being sent, in the user's words: null when the value is fine. The server checks everything
 * again; these only say it before, under the field, and keep an empty or unreadable number from being sent as 0.
 */

export function textProblem(value: string): string | null {
  return value.trim() === '' ? t('fieldRequired') : null
}

/** `value` comes from `toNumber`. `required`: the message for an empty field; without it an empty field is allowed. */
export function numberProblem(value: number | null, { min = 0, max, required }: { min?: number; max: number; required?: string }): string | null {
  if (value === null) return required ?? null
  if (!Number.isInteger(value)) return t('fieldNumber')
  return value < min || value > max ? t('fieldRange', { min: money(min), max: money(max) }) : null
}

/** Kilometres keep their decimal comma or point ("2,5"), one decimal; empty is null, anything else NaN. */
export function toKm(value: string): number | null {
  const text = value.trim().replace(',', '.')
  if (text === '') return null
  return /^-?\d+(\.\d+)?$/.test(text) ? Number(text) : Number.NaN
}

export function kmProblem(value: number | null, { min, max }: { min: number; max: number }): string | null {
  if (value === null) return null
  if (Number.isNaN(value)) return t('fieldKm')
  const oneDecimal = Math.abs(value * 10 - Math.round(value * 10)) < 1e-9
  const km = (number: number) => String(number).replace('.', ',')
  return value < min || value > max || !oneDecimal ? t('fieldRange', { min: km(min), max: km(max) }) : null
}
