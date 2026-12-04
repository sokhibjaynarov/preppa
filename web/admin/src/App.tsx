import { InternationalizationProvider, type ProviderMessagesByLocale } from '@astryxdesign/core/i18n'
import { LayerProvider } from '@astryxdesign/core/Layer'
import { Theme } from '@astryxdesign/core/theme'
import type { QueryClient } from '@tanstack/react-query'
import { AdminProviders } from './AdminProviders.tsx'
import { AppRoutes } from './AppRoutes.tsx'
import { AuthGate } from './auth/AuthGate.tsx'
import { defaultThemeSlug, themes } from './astryx-themes.ts'
import { uzbekAstryxMessages } from './i18n/astryxMessages.ts'
import { locale } from './i18n/index.ts'

type Props = {
  /** Tests pass a client without retries; the app creates its own. */
  queryClient?: QueryClient
  /** Astryx's own strings in the panel's language (`loadAstryxMessages`); Uzbek by default. */
  astryxMessages?: ProviderMessagesByLocale
}

export function App({ queryClient, astryxMessages = uzbekAstryxMessages }: Props) {
  return (
    <InternationalizationProvider locale={locale()} messages={astryxMessages}>
      <Theme theme={themes[defaultThemeSlug]}>
        <LayerProvider>
          <AuthGate>
            <AdminProviders queryClient={queryClient}>
              <AppRoutes />
            </AdminProviders>
          </AuthGate>
        </LayerProvider>
      </Theme>
    </InternationalizationProvider>
  )
}
