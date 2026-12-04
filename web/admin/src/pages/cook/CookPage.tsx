import { EmptyState } from '@astryxdesign/core/EmptyState'
import { VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Tab, TabList } from '@astryxdesign/core/TabList'
import { useParams, useSearchParams } from 'react-router'
import { ApiError } from '../../api/client.ts'
import { useCook } from '../../api/cooks.ts'
import { Page } from '../../components/Page.tsx'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { t } from '../../i18n/index.ts'
import { ActivityTab } from './ActivityTab.tsx'
import { CookHeader } from './CookHeader.tsx'
import { GeneralTab } from './GeneralTab.tsx'

const TABS = ['umumiy', 'faollik'] as const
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
  const [searchParams, setSearchParams] = useSearchParams()
  const tab: CookTab = searchParams.get('tab') === 'faollik' ? 'faollik' : 'umumiy'

  if (cook.isPending) return <PageLoading />
  if (cook.isError) {
    if (cook.error instanceof ApiError && cook.error.status === 404) return <CookNotFound />
    return <QueryError onRetry={() => void cook.refetch()} />
  }

  function selectTab(value: string) {
    const next = TABS.find((candidate) => candidate === value) ?? 'umumiy'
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
    <VStack gap={6}>
      <CookHeader cook={cook.data} />
      <TabList value={tab} onChange={selectTab} role="tablist" hasDivider>
        {TABS.map((value) => (
          <Tab key={value} value={value} label={t(`cook.tab.${value}`)} panelId={panelId(value)} />
        ))}
      </TabList>
      <VStack gap={6} role="tabpanel" id={panelId(tab)} aria-label={t(`cook.tab.${tab}`)}>
        {tab === 'umumiy' ? <GeneralTab cook={cook.data} /> : <ActivityTab cookId={id} />}
      </VStack>
    </VStack>
  )
}
