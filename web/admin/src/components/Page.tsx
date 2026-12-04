import { Layout, LayoutContent, VStack } from '@astryxdesign/core/Layout'
import type { ReactNode } from 'react'

type Props = {
  /** Names the content region. */
  label: string
  children: ReactNode
}

/** One page inside the shell: a centered, scrolling column (AppShell already renders <main>). */
export function Page({ label, children }: Props) {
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
