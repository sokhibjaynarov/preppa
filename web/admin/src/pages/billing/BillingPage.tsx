import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Tab, TabList } from '@astryxdesign/core/TabList'
import { useSearchParams } from 'react-router'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { Page } from '../../components/Page.tsx'
import { t } from '../../i18n/index.ts'
import { InvoicesTab } from './InvoicesTab.tsx'
import { PaymentDetailsForm } from './PaymentDetailsForm.tsx'
import { PlansTab } from './PlansTab.tsx'
import { ReportTab } from './ReportTab.tsx'

const TABS = ['fakturalar', 'tariflar', 'tushum', 'rekvizitlar'] as const
type BillingTab = (typeof TABS)[number]

function panelId(tab: BillingTab): string {
  return `billing-panel-${tab}`
}

/** "Billing" (SPEC "Super-admin panel" 5): owner only, support gets a 403 screen. */
export function BillingPage() {
  const isOwner = useIsOwner()
  const [searchParams, setSearchParams] = useSearchParams()
  const tab = TABS.find((value) => value === searchParams.get('tab')) ?? 'fakturalar'

  if (!isOwner) {
    return (
      <Page label={t('billing.title')}>
        <EmptyState
          title={t('billing.forbidden')}
          headingLevel={1}
          description={t('billing.forbiddenDescription')}
          actions={<Link href="/">{t('notFound.home')}</Link>}
        />
      </Page>
    )
  }

  function selectTab(value: string) {
    const next = TABS.find((candidate) => candidate === value) ?? 'fakturalar'
    // A tab switch drops the other tab's filters.
    setSearchParams(next === 'fakturalar' ? {} : { tab: next }, { replace: true })
  }

  return (
    <Page label={t('billing.title')}>
      <Heading level={1}>{t('billing.title')}</Heading>
      <TabList value={tab} onChange={selectTab} role="tablist" hasDivider aria-label={t('billing.tabs')}>
        {TABS.map((value) => (
          <Tab key={value} value={value} label={t(`billing.tab.${value}`)} panelId={panelId(value)} />
        ))}
      </TabList>
      <VStack gap={6} role="tabpanel" id={panelId(tab)} aria-label={t(`billing.tab.${tab}`)}>
        {tab === 'fakturalar' && <InvoicesTab />}
        {tab === 'tariflar' && <PlansTab />}
        {tab === 'tushum' && <ReportTab />}
        {tab === 'rekvizitlar' && <PaymentDetailsForm />}
      </VStack>
    </Page>
  )
}
