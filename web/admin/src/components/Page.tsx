import { Layout, LayoutContent, VStack } from '@astryxdesign/core/Layout'
import { useEffect, type ReactNode } from 'react'
import { t } from '../i18n/index.ts'

type Props = {
  /** Names the content region. */
  label: string
  children: ReactNode
}

/** One page inside the shell: a centered, scrolling column (AppShell already renders <main>). */
export function Page({ label, children }: Props) {
  // The tab and the history entry say which page this is.
  useEffect(() => {
    document.title = label === t('app.title') ? label : `${label} · ${t('app.title')}`
  }, [label])

  return (
    <Layout
      height="fill"
      contentWidth={1280}
      content={
        <LayoutContent label={label} padding={6}>
          <VStack gap={6}>{children}</VStack>
        </LayoutContent>
      }
    />
  )
}
