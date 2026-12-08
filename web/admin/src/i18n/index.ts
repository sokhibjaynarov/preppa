import { en } from './en.ts'
import { currentLanguage, type Language } from './language.ts'
import { ru } from './ru.ts'
import { uz, type MessageKey } from './uz.ts'

export type { MessageKey }

export type MessageVars = Record<string, string | number>

const dictionaries: Record<Language, Record<MessageKey, string>> = { uz, ru, en }

const LOCALES: Record<Language, string> = { uz: 'uz-Latn-UZ', ru: 'ru-RU', en: 'en-US' }

/** The BCP 47 locale for `Intl` formatting in the current UI language. */
export function locale(): string {
  return LOCALES[currentLanguage()]
}

/** The message for `key`; `{name}` placeholders are replaced from `vars`. */
export function t(key: MessageKey, vars?: MessageVars): string {
  const message = dictionaries[currentLanguage()][key]
  if (!vars) return message
  return message.replace(/\{(\w+)\}/g, (match, name: string) =>
    name in vars ? String(vars[name]) : match,
  )
}
