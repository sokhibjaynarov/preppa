import { ApiError } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'

/** The text for a failed call: the server's `code` when this screen knows it, else field or generic errors. */
export function errorText(error: unknown): string {
  if (error instanceof ApiError) {
    const key = `code_${error.code ?? ''}`
    if (error.code && hasKey(key)) return t(key)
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


export type ButtonVariant = 'primary' | 'secondary' | 'soft' | 'danger' | 'link'

const buttonVariants: Record<ButtonVariant, string> = {
  primary: 'w-full bg-tg-button text-tg-button-text',
  secondary: 'bg-tg-button/15 text-tg-link',
  soft: 'bg-tg-section text-tg-link',
  danger: 'bg-tg-danger/12 text-tg-danger',
  link: 'bg-transparent px-1 text-tg-link',
}

/** The classes of `Button`, for a link styled as one. */
export function buttonClass(variant: ButtonVariant, block = false): string {
  return `inline-flex min-h-11 items-center justify-center gap-2 rounded-control px-4 font-semibold disabled:opacity-50 ${buttonVariants[variant]}${block ? ' w-full' : ''}`
}
