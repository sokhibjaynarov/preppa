import { Heading } from '@astryxdesign/core/Heading'
import { useDashboard } from '../../api/dashboard.ts'
import { Page } from '../../components/Page.tsx'
import { QueryView } from '../../components/QueryView.tsx'
import { t } from '../../i18n/index.ts'
import { AttentionList } from './AttentionList.tsx'
import { KpiCards } from './KpiCards.tsx'
import { PlatformChart } from './PlatformChart.tsx'

export function DashboardPage() {
  const dashboard = useDashboard()

  return (
    <Page label={t('dashboard.title')}>
      <Heading level={1}>{t('dashboard.title')}</Heading>
      <QueryView query={dashboard}>
        {(data) => (
          <>
            <KpiCards kpis={data.kpis} />
            <PlatformChart days={data.days} />
            <AttentionList items={data.attention} />
          </>
        )}
      </QueryView>
    </Page>
  )
}
