import { Heading } from '@astryxdesign/core/Heading'
import { useDashboard } from '../../api/dashboard.ts'
import { Page } from '../../components/Page.tsx'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { t } from '../../i18n/index.ts'
import { AttentionList } from './AttentionList.tsx'
import { KpiCards } from './KpiCards.tsx'
import { PlatformChart } from './PlatformChart.tsx'

export function DashboardPage() {
  const dashboard = useDashboard()

  return (
    <Page label={t('dashboard.title')}>
      <Heading level={1}>{t('dashboard.title')}</Heading>
      {dashboard.isPending ? (
        <PageLoading />
      ) : dashboard.isError ? (
        <QueryError onRetry={() => void dashboard.refetch()} />
      ) : (
        <>
          <KpiCards kpis={dashboard.data.kpis} />
          <PlatformChart days={dashboard.data.days} />
          <AttentionList items={dashboard.data.attention} />
        </>
      )}
    </Page>
  )
}
