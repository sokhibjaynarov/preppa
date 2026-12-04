import { retrieveLaunchParams, retrieveRawInitData } from '@tma.js/sdk-react'

/** `?b=<botId>` as a positive integer, otherwise null. */
export function readBotId(search: string): number | null {
  const value = new URLSearchParams(search).get('b')
  if (value === null || !/^[1-9]\d*$/.test(value)) return null
  const botId = Number(value)
  return Number.isSafeInteger(botId) ? botId : null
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
