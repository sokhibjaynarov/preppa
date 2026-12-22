import type { Language } from '../i18n/index.ts'

type CrashTexts = { title: string; text: string; reload: string; loading: string }

/**
 * The texts of the crash screen. Not in src/i18n on purpose: this screen also shows when the dictionaries, the language
 * or the session are what failed.
 */
export const crashTexts: Record<Language, CrashTexts> = {
  uz: { title: 'Xatolik yuz berdi', text: "Sahifa ochilmadi. Uni qayta yuklab ko'ring.", reload: 'Qayta yuklash', loading: 'Yuklanmoqda…' },
  ru: { title: 'Произошла ошибка', text: 'Страница не открылась. Попробуйте загрузить её снова.', reload: 'Перезагрузить', loading: 'Загрузка…' },
  en: { title: 'Something went wrong', text: "The page didn't open. Try loading it again.", reload: 'Reload', loading: 'Loading…' },
}

/** `<html lang>` is the language known so far: the saved one, else Telegram's, else Uzbek (`syncDocumentLanguage`). */
export function knownTexts(): CrashTexts {
  const language = document.documentElement.lang
  return language === 'ru' || language === 'en' ? crashTexts[language] : crashTexts.uz
}
