import { Card } from '@astryxdesign/core/Card'
import { Grid } from '@astryxdesign/core/Grid'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { VisuallyHidden } from '@astryxdesign/core/VisuallyHidden'
import type { DashboardKpis } from '../../api/types.ts'
import { formatMoney, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

type KpiProps = {
  label: string
  value: string
  details?: string[]
}

function Kpi({ label, value, details = [] }: KpiProps) {
  return (
    <Card>
      <VStack gap={2}>
        <Heading level={4} accessibilityLevel={3} color="secondary">
          {label}
        </Heading>
        <Text type="display-3" hasTabularNumbers>
          {value}
        </Text>
        {details.map((detail) => (
          <Text key={detail} type="supporting" color="secondary">
            {detail}
          </Text>
        ))}
      </VStack>
    </Card>
  )
}

export function KpiCards({ kpis }: { kpis: DashboardKpis }) {
  return (
    <VStack gap={3} as="section" aria-labelledby="kpi-heading">
      <VisuallyHidden as="h2" id="kpi-heading">
        {t('dashboard.kpis')}
      </VisuallyHidden>
      <Grid columns={{ minWidth: 220, repeat: 'fit' }} gap={4}>
        <Kpi
          label={t('kpi.active')}
          value={`${formatNumber(kpis.activeToday)} / ${formatNumber(kpis.cooks)}`}
          details={[
            t('kpi.activeToday', { active: kpis.activeToday, total: kpis.cooks }),
            t('kpi.activeWeek', { active: kpis.activeWeek, total: kpis.cooks }),
          ]}
        />
        <Kpi label={t('kpi.ordersToday')} value={formatNumber(kpis.ordersToday)} />
        <Kpi label={t('kpi.gmvToday')} value={formatMoney(kpis.gmvToday)} />
        <Kpi label={t('kpi.mrr')} value={formatMoney(kpis.mrr)} />
        <Kpi label={t('kpi.trials')} value={formatNumber(kpis.trials)} />
        <Kpi
          label={t('kpi.overdue')}
          value={formatMoney(kpis.overdueAmount)}
          details={[t('kpi.overdueCooks', { count: kpis.overdueCooks })]}
        />
      </Grid>
    </VStack>
  )
}
