import { currentLanguage, type Language } from '../i18n/language.ts'

// Its own texts and plain HTML: whatever broke may be the dictionaries or the component library.
const TEXTS: Record<Language, { title: string; reload: string }> = {
  uz: { title: "Sahifani ko'rsatib bo'lmadi.", reload: 'Qayta yuklash' },
  ru: { title: 'Не удалось показать страницу.', reload: 'Перезагрузить' },
  en: { title: 'The page could not be shown.', reload: 'Reload' },
}

export function RootFallback() {
  const texts = TEXTS[currentLanguage()]
  return (
    <div role="alert" style={{ padding: 24, fontFamily: 'system-ui, sans-serif' }}>
      <p>{texts.title}</p>
      <button type="button" style={{ font: 'inherit', padding: '8px 16px' }} onClick={() => window.location.reload()}>
        {texts.reload}
      </button>
    </div>
  )
}
