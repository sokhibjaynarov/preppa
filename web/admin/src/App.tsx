import { Heading } from '@astryxdesign/core/Heading'
import { Layout, LayoutContent } from '@astryxdesign/core/Layout'
import { Theme } from '@astryxdesign/core/theme'
import { AuthGate } from './auth/AuthGate.tsx'
import { defaultThemeSlug, themes } from './astryx-themes.ts'
import { t } from './i18n/index.ts'

export function App() {
  return (
    <Theme theme={themes[defaultThemeSlug]}>
      <AuthGate>
        <Layout
          content={
            <LayoutContent role="main" label={t('app.title')} padding={4}>
              <Heading level={1}>{t('app.title')}</Heading>
            </LayoutContent>
          }
        />
      </AuthGate>
    </Theme>
  )
}
