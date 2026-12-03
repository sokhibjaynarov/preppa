import { ru } from './ru.ts'
import { uz, type MessageKey } from './uz.ts'

export type { MessageKey }

export function t(key: MessageKey): string {
  const isRussian = typeof navigator !== 'undefined' && navigator.language.toLowerCase().startsWith('ru')
  return (isRussian ? ru : uz)[key]
}
