import { readLanguageCode } from '../auth/launchParams.ts'
import { ru } from './ru.ts'
import { uz } from './uz.ts'
import type { MessageKey } from './uz.ts'

export type { MessageKey }

export type Language = 'uz' | 'ru'

let chosen: Language | null = null

/**
 * The language the user picked in their profile (the server stores it); it wins over Telegram's `language_code`.
 * Null goes back to Telegram's. Callers re-render after changing it: `t()` reads it at render time.
 */
export function setLanguage(language: Language | null): void {
  chosen = language
  syncDocumentLanguage()
}

/** `<html lang>` follows the display language (screen readers, hyphenation, the pickers that honour it). */
export function syncDocumentLanguage(): void {
  if (typeof document !== 'undefined') document.documentElement.lang = currentLanguage()
}

/** The display language: the chosen one, else `ru` when Telegram says so, else Uzbek. */
export function currentLanguage(): Language {
  return chosen ?? (readLanguageCode() === 'ru' ? 'ru' : 'uz')
}

export function t(key: MessageKey, params?: Record<string, string>): string {
  const dictionary: Record<MessageKey, string> = currentLanguage() === 'ru' ? ru : uz
  const template = dictionary[key] ?? key
  if (!params) return template
  return template.replace(/\{(\w+)\}/g, (match, name: string) => params[name] ?? match)
}
