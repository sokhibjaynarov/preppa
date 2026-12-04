import { ru } from './ru.ts'
import { uz, type MessageKey } from './uz.ts'

export type { MessageKey }

export type MessageVars = Record<string, string | number>

function isRussian(): boolean {
  return typeof navigator !== 'undefined' && navigator.language.toLowerCase().startsWith('ru')
}

/** The BCP 47 locale for `Intl` formatting in the current UI language. */
export function locale(): string {
  return isRussian() ? 'ru-RU' : 'uz-Latn-UZ'
}

/** The message for `key`; `{name}` placeholders are replaced from `vars`. */
export function t(key: MessageKey, vars?: MessageVars): string {
  const message = (isRussian() ? ru : uz)[key]
  if (!vars) return message
  return message.replace(/\{(\w+)\}/g, (match, name: string) =>
    name in vars ? String(vars[name]) : match,
  )
}
