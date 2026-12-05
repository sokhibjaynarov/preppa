import { Heading } from '@astryxdesign/core/Heading'
import { Page } from '../../components/Page.tsx'
import { t } from '../../i18n/index.ts'
import { AuditTable } from './AuditTable.tsx'

/** "Audit log" (SPEC): every audited action across cooks; support reads it without billing rows. */
export function AuditPage() {
  return (
    <Page label={t('audit.title')}>
      <Heading level={1}>{t('audit.title')}</Heading>
      <AuditTable hasFilters />
    </Page>
  )
}
