import { languages, setLanguage, syncDocumentLanguage } from '../i18n/index.ts'
import type { Language } from '../i18n/index.ts'

const KEY = 'preppa.site.language'

/** The visitor's own choice, else Russian for a Russian browser, else Uzbek; English is only chosen. */
export function startLanguage(): void {
  let kept: string | null = null
  try {
    kept = window.localStorage.getItem(KEY)
  } catch {
    // Blocked storage: the choice lasts as long as the page.
  }
  const language = languages.find((candidate) => candidate === kept) ?? (navigator.language.toLowerCase().startsWith('ru') ? 'ru' : 'uz')
  setLanguage(language)
  syncDocumentLanguage()
}

export function chooseLanguage(language: Language): void {
  setLanguage(language)
  try {
    window.localStorage.setItem(KEY, language)
  } catch {
    // As above.
  }
}
