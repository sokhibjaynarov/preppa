import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { Link } from '@astryxdesign/core/Link'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { Page } from '../../components/Page.tsx'
import { t } from '../../i18n/index.ts'
import { AdminUsersCard } from './AdminUsersCard.tsx'
import { InvitesCard } from './InvitesCard.tsx'
import { PlatformSettingsForm } from './PlatformSettingsForm.tsx'
import { TemplatesCard } from './TemplatesCard.tsx'

/** "Sozlamalar" (owner only; support gets a refusal page): platform settings, admins and the shared bot texts. */
export function SettingsPage() {
  const isOwner = useIsOwner()

  if (!isOwner) {
    return (
      <Page label={t('settingsPage.title')}>
        <EmptyState
          title={t('settingsPage.forbidden')}
          headingLevel={1}
          description={t('settingsPage.forbiddenDescription')}
          actions={<Link href="/">{t('notFound.home')}</Link>}
        />
      </Page>
    )
  }

  return (
    <Page label={t('settingsPage.title')}>
      <Heading level={1}>{t('settingsPage.title')}</Heading>
      <PlatformSettingsForm />
      <AdminUsersCard />
      <InvitesCard />
      <TemplatesCard />
    </Page>
  )
}
