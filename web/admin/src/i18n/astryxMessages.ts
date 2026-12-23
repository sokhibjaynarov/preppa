import type { ProviderMessagesByLocale } from '@astryxdesign/core/i18n'
import { astryxUz } from './astryxUz.ts'
import { currentLanguage, type Language } from './language.ts'

/** Astryx's own strings (field marks, counters, table and toast labels) in Uzbek, the default language. */
export const uzbekAstryxMessages: ProviderMessagesByLocale = { 'uz-Latn-UZ': astryxUz }

/** English is Astryx's built-in default: no catalog to load. */
export const englishAstryxMessages: ProviderMessagesByLocale = {}

/** The catalog for `language`: Russian (Astryx's own, and what it lacks) is loaded only when the panel is in Russian. */
export async function loadAstryxMessages(language: Language = currentLanguage()): Promise<ProviderMessagesByLocale> {
  if (language === 'en') return englishAstryxMessages
  if (language === 'uz') return uzbekAstryxMessages
  const [{ default: russian }, { astryxRu }] = await Promise.all([
    import('@astryxdesign/core/locales/ru-RU.generated.js'),
    import('./astryxRu.ts'),
  ])
  return { 'ru-RU': { ...astryxRu, ...russian } }
}
