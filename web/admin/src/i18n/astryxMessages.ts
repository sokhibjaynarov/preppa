import type { ProviderMessagesByLocale } from '@astryxdesign/core/i18n'
import { astryxUz } from './astryxUz.ts'
import { locale } from './index.ts'

/** Astryx's own strings (field marks, counters, table and toast labels) in Uzbek, the default language. */
export const uzbekAstryxMessages: ProviderMessagesByLocale = { 'uz-Latn-UZ': astryxUz }

/** The catalog for the current language: Russian (Astryx's own) is loaded only when the panel is in Russian. */
export async function loadAstryxMessages(): Promise<ProviderMessagesByLocale> {
  if (locale() !== 'ru-RU') return uzbekAstryxMessages
  const { default: russian } = await import('@astryxdesign/core/locales/ru-RU.generated.js')
  return { 'ru-RU': russian }
}
