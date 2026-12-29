import { EmptyState } from '@astryxdesign/core/EmptyState'
import { VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Tab, TabList } from '@astryxdesign/core/TabList'
import { useState } from 'react'
import { useParams, useSearchParams } from 'react-router'
import { ApiError } from '../../api/client.ts'
import { useCook } from '../../api/cooks.ts'
import { Page } from '../../components/Page.tsx'
import { QueryView } from '../../components/QueryView.tsx'
import { t } from '../../i18n/index.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { ActivityTab } from './ActivityTab.tsx'
import { AddressesTab } from './AddressesTab.tsx'
import { AuditTab } from './AuditTab.tsx'
import { BillingTab } from './BillingTab.tsx'
import { BotTab } from './BotTab.tsx'
import { CookHeader } from './CookHeader.tsx'
import { ErrorsTab } from './ErrorsTab.tsx'
import { GeneralTab } from './GeneralTab.tsx'
import { SiteTab } from './SiteTab.tsx'

const TABS = ['umumiy', 'faollik', 'bot', 'sayt', 'manzillar', 'billing', 'xatolar', 'audit'] as const
type CookTab = (typeof TABS)[number]

function panelId(tab: CookTab): string {
  return `cook-panel-${tab}`
}

function CookNotFound() {
  return (
    <EmptyState
      title={t('cook.notFound')}
      headingLevel={1}
      description={t('cook.notFoundDescription')}
      actions={<Link href="/cooks">{t('cook.back')}</Link>}
    />
  )
}

export function CookPage() {
  const params = useParams()
  const id = Number(params.id)
  const isValidId = Number.isSafeInteger(id) && id > 0

  return (
    <Page label={t('nav.cooks')}>
      <Link href="/cooks">{`← ${t('cook.back')}`}</Link>
      {isValidId ? <CookCard id={id} /> : <CookNotFound />}
    </Page>
  )
}

function CookCard({ id }: { id: number }) {
  const cook = useCook(id)
  const isOwner = useIsOwner()
  const [searchParams, setSearchParams] = useSearchParams()
  // Billing is the owner's (support: no tab, `?tab=billing` falls back to "Umumiy").
  const tabs = TABS.filter((value) => value !== 'billing' || isOwner)
  const tab: CookTab = tabs.find((value) => value === searchParams.get('tab')) ?? 'umumiy'

  // "Oshpazga topshirish" sits above the tabs: it opens "Umumiy" and asks its card to take the focus.
  const [wantsHandover, setWantsHandover] = useState(false)

  if (cook.error instanceof ApiError && cook.error.status === 404) return <CookNotFound />

  function selectTab(value: string) {
    const next = tabs.find((candidate) => candidate === value) ?? 'umumiy'
    setSearchParams(
      (previous) => {
        const updated = new URLSearchParams(previous)
        if (next === 'umumiy') updated.delete('tab')
        else updated.set('tab', next)
        return updated
      },
      { replace: true },
    )
  }

  return (
    <QueryView query={cook}>
      {(data) => (
        <VStack gap={6}>
          <CookHeader
            cook={data}
            onHandover={() => {
              selectTab('umumiy')
              setWantsHandover(true)
            }}
          />
          <TabList value={tab} onChange={selectTab} role="tablist" hasDivider>
            {tabs.map((value) => (
              <Tab key={value} value={value} label={t(`cook.tab.${value}`)} panelId={panelId(value)} />
            ))}
          </TabList>
          <VStack gap={6} role="tabpanel" id={panelId(tab)} aria-label={t(`cook.tab.${tab}`)}>
            {tab === 'umumiy' && (
              <GeneralTab cook={data} focusHandover={wantsHandover} onHandoverFocused={() => setWantsHandover(false)} />
            )}
            {tab === 'faollik' && <ActivityTab cookId={id} />}
            {tab === 'bot' && <BotTab cookId={id} />}
            {tab === 'sayt' && <SiteTab cookId={id} />}
            {tab === 'manzillar' && <AddressesTab cookId={id} />}
            {tab === 'billing' && <BillingTab cook={data} />}
            {tab === 'xatolar' && <ErrorsTab cookId={id} />}
            {tab === 'audit' && <AuditTab cookId={id} />}
          </VStack>
        </VStack>
      )}
    </QueryView>
  )
}
