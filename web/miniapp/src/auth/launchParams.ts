import { retrieveLaunchParams, retrieveRawInitData } from '@tma.js/sdk-react'
import { keepOneTimePage } from '../errors/chunks.ts'

/** `?b=<botId>` as a positive integer, otherwise null. */
export function readBotId(search: string): number | null {
  const value = new URLSearchParams(search).get('b')
  if (value === null || !/^[1-9]\d*$/.test(value)) return null
  const botId = Number(value)
  return Number.isSafeInteger(botId) ? botId : null
}

/**
 * The one-time code of "Oshpaz nomidan kirish" (`#imp=<code>`, the admin panel opens it in a browser tab); null
 * without one. Read once: the code leaves the URL at once (`history.replaceState`, the rest of the fragment stays), so
 * it is neither in the address bar nor in the history. An empty `#imp=` is an empty code (an invalid link).
 */
export function readImpersonationCode(): string | null {
  const { hash, pathname, search } = window.location
  if (!hash.startsWith('#')) return null
  const params = new URLSearchParams(hash.slice(1))
  const code = params.get('imp')
  if (code === null) return null
  keepOneTimePage()
  params.delete('imp')
  const rest = params.toString()
  window.history.replaceState(window.history.state, '', `${pathname}${search}${rest ? `#${rest}` : ''}`)
  return code
}

/** Raw Telegram initData; null outside Telegram. */
export function readInitData(): string | null {
  try {
    return retrieveRawInitData() || null
  } catch {
    return null
  }
}

/** The Telegram user's `language_code`, for display only. */
export function readLanguageCode(): string | null {
  try {
    return retrieveLaunchParams().tgWebAppData?.user?.language_code ?? null
  } catch {
    return null
  }
}

/** Telegram's `start_param` (`startapp=…` of a Main Mini App link); null outside Telegram or without one. */
export function readStartParam(): string | null {
  try {
    return retrieveLaunchParams().tgWebAppStartParam || null
  } catch {
    return null
  }
}

/** The Telegram user's first name, to prefill the profile; null outside Telegram. */
export function readFirstName(): string | null {
  try {
    return retrieveLaunchParams().tgWebAppData?.user?.first_name ?? null
  } catch {
    return null
  }
}
