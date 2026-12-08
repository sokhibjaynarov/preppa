import { afterEach, describe, expect, it, vi } from 'vitest'
import { locale, t } from './index.ts'
import { currentLanguage, LANGUAGE_STORAGE_KEY, reloadSavedLanguage, setLanguage } from './language.ts'

function browser(language: string) {
  vi.spyOn(navigator, 'language', 'get').mockReturnValue(language)
}

describe('panel language', () => {
  afterEach(() => vi.restoreAllMocks())

  it('with nothing saved follows the browser: Russian gets Russian, everything else Uzbek', () => {
    browser('ru-RU')
    expect(currentLanguage()).toBe('ru')
    browser('uz-UZ')
    expect(currentLanguage()).toBe('uz')
    browser('de-DE')
    expect(currentLanguage()).toBe('uz')
  })

  it('never gives an English browser English by itself', () => {
    browser('en-US')
    expect(currentLanguage()).toBe('uz')
    expect(locale()).toBe('uz-Latn-UZ')
  })

  it('a saved language wins over the browser', () => {
    browser('ru-RU')
    localStorage.setItem(LANGUAGE_STORAGE_KEY, 'en')
    reloadSavedLanguage()

    expect(currentLanguage()).toBe('en')
    expect(locale()).toBe('en-US')
    expect(t('nav.cooks')).toBe('Cooks')
  })

  it('ignores a saved value that is not a language', () => {
    browser('ru-RU')
    localStorage.setItem(LANGUAGE_STORAGE_KEY, 'de')
    reloadSavedLanguage()

    expect(currentLanguage()).toBe('ru')
  })

  it('saves the choice', () => {
    browser('uz')
    setLanguage('ru')

    expect(localStorage.getItem(LANGUAGE_STORAGE_KEY)).toBe('ru')
    reloadSavedLanguage()
    expect(currentLanguage()).toBe('ru')
    expect(t('nav.cooks')).toBe('Повара')
  })

  it('still switches when storage throws, and reads as nothing saved', () => {
    browser('uz')
    const blocked = () => {
      throw new DOMException('blocked', 'SecurityError')
    }
    vi.stubGlobal('localStorage', { getItem: blocked, setItem: blocked, removeItem: blocked })

    expect(() => setLanguage('en')).not.toThrow()
    expect(currentLanguage()).toBe('en')
    reloadSavedLanguage()
    expect(currentLanguage()).toBe('uz')
  })
})
