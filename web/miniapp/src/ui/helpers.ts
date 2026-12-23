import { ApiError } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'
import { controlBox } from './tokens.ts'

/** The text for a failed call: the server's `code` when this screen knows it, else field or generic errors. */
export function errorText(error: unknown): string {
  if (error instanceof ApiError) {
    const key = `code_${error.code ?? ''}`
    if (error.code && hasKey(key)) return t(key)
    if (error.status === 400) return t('checkFields')
  }

  return t('error')
}

/** The server's answer is that this is no longer there: a retry changes nothing, and old data must not stay on screen. */
export function isGone(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404
}

export type Read = { data: unknown; error: unknown; refetch: () => unknown }

/** A read with nothing to show: it failed before any answer came, or the thing is gone. */
export function readFailed(query: Read): boolean {
  return query.error != null && (query.data === undefined || isGone(query.error))
}

function hasKey(key: string): key is MessageKey {
  return t(key as MessageKey) !== key
}

/**
 * A whole number as people type it, for money and counts: spaces, dots, commas and apostrophes separate thousands, in
 * every language ("25.000" is 25 000, never 25). An empty field is null, never 0; anything else that is not digits is
 * NaN, which the form refuses (`numberProblem`). A leading minus stays, so that a negative amount is refused, not flipped.
 */
export function toNumber(value: string): number | null {
  const text = value.replace(/[\s.,'’‘ʼʻ`]/g, '')
  if (text === '') return value.trim() === '' ? null : Number.NaN
  return /^-?\d+$/.test(text) ? Number(text) : Number.NaN
}


export type ButtonVariant = 'primary' | 'secondary' | 'soft' | 'danger' | 'link' | 'danger-link'

const buttonVariants: Record<ButtonVariant, string> = {
  primary: 'w-full bg-tg-button px-4 text-tg-button-text',
  secondary: 'bg-tg-button/15 px-4 text-tg-link-ink',
  soft: 'bg-tg-section px-4 text-tg-link-ink',
  danger: 'bg-tg-danger/12 px-4 text-tg-danger-ink',
  link: '-mx-1 bg-transparent px-1 text-tg-link-ink',
  'danger-link': '-mx-1 bg-transparent px-1 text-tg-danger-ink',
}

/**
 * The classes of `Button`, for a link styled as one. `wrap-normal`: the app's own words are never cut in two, so a button
 * next to a long title keeps its longest word. A name that somebody typed goes into `<span className="wrap-anywhere">`.
 */
export function buttonClass(variant: ButtonVariant, block = false): string {
  return `inline-flex ${controlBox} items-center justify-center gap-2 py-1 font-semibold wrap-normal disabled:opacity-50 ${buttonVariants[variant]}${block ? ' w-full' : ''}`
}

/** A rounded card list whose direct `li` children are rows (for lists that lay out their own row content). */
export const listClass = 'mb-3 divide-y divide-tg-line overflow-hidden rounded-card bg-tg-section *:flex *:min-h-11 *:items-center *:justify-between *:gap-3 *:px-4 *:py-3'

/** A row that is one button over its whole line, inside a `listClass` row. */
export const rowButtonClass = 'flex min-h-11 w-full min-w-0 items-center justify-between gap-3 text-left'
