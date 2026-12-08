import { useSyncExternalStore } from 'react'

export type Language = 'uz' | 'ru' | 'en'

export const LANGUAGES: readonly Language[] = ['uz', 'ru', 'en']

/** Each language named in itself, as the switcher shows it. */
export const LANGUAGE_NAMES: Record<Language, string> = { uz: 'O‘zbekcha', ru: 'Русский', en: 'English' }

/** The panel's language choice in `localStorage`; every access may throw (private mode, blocked storage). */
export const LANGUAGE_STORAGE_KEY = 'oshpazim.admin.language'

function isLanguage(value: unknown): value is Language {
  return value === 'uz' || value === 'ru' || value === 'en'
}

/** `undefined`: not read yet; `null`: nothing saved. */
let saved: Language | null | undefined
const listeners = new Set<() => void>()

function readSaved(): Language | null {
  try {
    const value = localStorage.getItem(LANGUAGE_STORAGE_KEY)
    return isLanguage(value) ? value : null
  } catch {
    return null
  }
}

/** With nothing saved: a Russian browser gets Russian, every other one (English too) Uzbek. */
export function browserLanguage(): Language {
  return typeof navigator !== 'undefined' && navigator.language.toLowerCase().startsWith('ru') ? 'ru' : 'uz'
}

/** The panel's language: the saved choice, else the browser's. */
export function currentLanguage(): Language {
  if (saved === undefined) saved = readSaved()
  return saved ?? browserLanguage()
}

/** Saves the choice and re-renders the panel in it. */
export function setLanguage(language: Language): void {
  saved = language
  try {
    localStorage.setItem(LANGUAGE_STORAGE_KEY, language)
  } catch {
    // Storage unavailable: the choice lasts until the page reloads.
  }
  for (const listener of listeners) listener()
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

/** The current language; the component re-renders when it changes. */
export function useLanguage(): Language {
  return useSyncExternalStore(subscribe, currentLanguage, currentLanguage)
}

/** Forgets the cached choice: the next read sees `localStorage` again (tests). */
export function reloadSavedLanguage(): void {
  saved = undefined
}
