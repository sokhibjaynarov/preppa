import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Page } from '../components/Page.tsx'
import { t } from '../i18n/index.ts'

export function NotFoundPage() {
  return (
    <Page label={t('notFound.title')}>
      <EmptyState
        title={t('notFound.title')}
        headingLevel={1}
        description={t('notFound.description')}
        actions={<Button label={t('notFound.home')} variant="primary" href="/" />}
      />
    </Page>
  )
}
