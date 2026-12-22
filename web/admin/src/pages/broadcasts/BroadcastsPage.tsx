import { useState } from 'react'
import type { Broadcast } from '../../api/types.ts'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { Link } from '@astryxdesign/core/Link'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { Page } from '../../components/Page.tsx'
import { t } from '../../i18n/index.ts'
import { BroadcastComposer } from './BroadcastComposer.tsx'
import { BroadcastHistory } from './BroadcastHistory.tsx'

/** "Xabarnoma" (SPEC "Super-admin panel": owner only, support gets a 403 screen). */
export function BroadcastsPage() {
  const isOwner = useIsOwner()
  const [opened, setOpened] = useState<{ draft: Broadcast | null; nonce: number }>({ draft: null, nonce: 0 })

  if (!isOwner) {
    return (
      <Page label={t('broadcasts.title')}>
        <EmptyState
          title={t('broadcasts.forbidden')}
          headingLevel={1}
          description={t('broadcasts.forbiddenDescription')}
          actions={<Link href="/">{t('notFound.home')}</Link>}
        />
      </Page>
    )
  }

  return (
    <Page label={t('broadcasts.title')}>
      <Heading level={1}>{t('broadcasts.title')}</Heading>
      {/* Keyed: opening a draft starts the composer over with it. */}
      <BroadcastComposer key={opened.nonce} draft={opened.draft} />
      <BroadcastHistory onResume={(draft) => setOpened((previous) => ({ draft, nonce: previous.nonce + 1 }))} />
    </Page>
  )
}
