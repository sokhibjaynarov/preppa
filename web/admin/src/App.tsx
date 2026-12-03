import { Heading } from '@astryxdesign/core/Heading'
import { Layout, LayoutContent } from '@astryxdesign/core/Layout'
import { Theme } from '@astryxdesign/core/theme'
import { defaultThemeSlug, themes } from './astryx-themes.ts'

export function App() {
  return (
    <Theme theme={themes[defaultThemeSlug]}>
      <Layout
        content={
          <LayoutContent role="main" label="Oshpazim admin" padding={4}>
            <Heading level={1}>Oshpazim admin</Heading>
          </LayoutContent>
        }
      />
    </Theme>
  )
}
