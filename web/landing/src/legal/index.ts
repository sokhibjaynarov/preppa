import type { Lang, PageName } from '../i18n/index.ts'
import { en } from './en.ts'
import { ru } from './ru.ts'
import type { LegalDocument, LegalTexts } from './types.ts'
import { uz } from './uz.ts'

export type { LegalDocument, LegalTexts }

export type DocumentName = Exclude<PageName, ''>

export const legalTexts: Record<Lang, LegalTexts> = { uz, ru, en }

export function legalDocument(lang: Lang, name: DocumentName, options: { analytics: boolean }): LegalDocument {
  return name === 'privacy' ? legalTexts[lang].privacy(options) : legalTexts[lang].terms
}
