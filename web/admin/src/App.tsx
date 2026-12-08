import { InternationalizationProvider, type ProviderMessagesByLocale } from '@astryxdesign/core/i18n'
import { LayerProvider } from '@astryxdesign/core/Layer'
import { Theme } from '@astryxdesign/core/theme'
import type { QueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { AdminProviders } from './AdminProviders.tsx'
import { AppRoutes } from './AppRoutes.tsx'
import { AuthGate } from './auth/AuthGate.tsx'
import { defaultThemeSlug, themes } from './astryx-themes.ts'
import { loadAstryxMessages, uzbekAstryxMessages } from './i18n/astryxMessages.ts'
import { locale } from './i18n/index.ts'
import { currentLanguage, useLanguage, type Language } from './i18n/language.ts'

type Props = {
  /** Tests pass a client without retries; the app creates its own. */
  queryClient?: QueryClient
  /** Astryx's own strings in the panel's starting language (`loadAstryxMessages`); Uzbek by default. */
  astryxMessages?: ProviderMessagesByLocale
}

type LoadedCatalog = { language: Language; messages: ProviderMessagesByLocale }

export function App({ queryClient, astryxMessages = uzbekAstryxMessages }: Props) {
  const language = useLanguage()
  const [catalog, setCatalog] = useState<LoadedCatalog>(() => ({ language: currentLanguage(), messages: astryxMessages }))

  // A switch loads Astryx's catalog for the new language; until it arrives Astryx falls back to its English.
  useEffect(() => {
    if (catalog.language === language) return
    let isCurrent = true
    void loadAstryxMessages(language).then((messages) => {
      if (isCurrent) setCatalog({ language, messages })
    })
    return () => {
      isCurrent = false
    }
  }, [language, catalog.language])

  useEffect(() => {
    document.documentElement.lang = language
  }, [language])

  return (
    <InternationalizationProvider locale={locale()} messages={catalog.messages}>
      <Theme theme={themes[defaultThemeSlug]}>
        <LayerProvider>
          <AuthGate>
            <AdminProviders queryClient={queryClient}>
              {/* Texts come from `t()` at render time: a remount on a language switch redraws every page (memoized
                  columns too), while the query cache and the router above it stay. */}
              <AppRoutes key={language} />
            </AdminProviders>
          </AuthGate>
        </LayerProvider>
      </Theme>
    </InternationalizationProvider>
  )
}
