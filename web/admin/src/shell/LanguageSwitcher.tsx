import { Selector } from '@astryxdesign/core/Selector'
import { t } from '../i18n/index.ts'
import { LANGUAGE_NAMES, LANGUAGES, setLanguage, useLanguage, type Language } from '../i18n/language.ts'

const options = LANGUAGES.map((language) => ({ value: language, label: LANGUAGE_NAMES[language] }))

function isLanguage(value: string | null): value is Language {
  return LANGUAGES.some((language) => language === value)
}

/** The panel's language (uz / ru / en, each named in itself); the choice is saved in this browser. */
export function LanguageSwitcher() {
  const language = useLanguage()
  return (
    <Selector
      label={t('language.label')}
      isLabelHidden
      size="sm"
      variant="secondary"
      width="100%"
      options={options}
      value={language}
      onChange={(value) => {
        if (isLanguage(value)) setLanguage(value)
      }}
    />
  )
}
