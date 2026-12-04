import { readLanguageCode } from '../auth/launchParams.ts'
import { ru } from './ru.ts'
import { uz } from './uz.ts'
import type { MessageKey } from './uz.ts'

export type { MessageKey }

/** Display-only: `ru` selects Russian, anything else Uzbek. The server is the authority. */
export function t(key: MessageKey, params?: Record<string, string>): string {
  const dictionary: Record<MessageKey, string> = readLanguageCode() === 'ru' ? ru : uz
  const template = dictionary[key] ?? key
  if (!params) return template
  return template.replace(/\{(\w+)\}/g, (match, name: string) => params[name] ?? match)
}
