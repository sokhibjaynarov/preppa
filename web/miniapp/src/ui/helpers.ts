import { ApiError } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'

/** The text for a failed call: the server's `code` when this screen knows it, else field or generic errors. */
export function errorText(error: unknown): string {
  if (error instanceof ApiError) {
    const key = `code_${error.code ?? ''}`
    if (error.code && hasKey(key)) return t(key)
    const photoKey = `photo_${error.code ?? ''}`
    if (error.code && hasKey(photoKey)) return t(photoKey)
    if (error.status === 400) return t('checkFields')
  }

  return t('error')
}

function hasKey(key: string): key is MessageKey {
  return t(key as MessageKey) !== key
}

/** Digits of a number field; empty → null. */
export function toNumber(value: string): number | null {
  const digits = value.replace(/\s/g, '')
  return digits === '' ? null : Number(digits)
}

