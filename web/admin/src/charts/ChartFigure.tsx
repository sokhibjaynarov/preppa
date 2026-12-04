import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Table, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { VisuallyHidden } from '@astryxdesign/core/VisuallyHidden'
import { lazy, Suspense } from 'react'
import { PageLoading } from '../components/PageLoading.tsx'
import { t } from '../i18n/index.ts'
import type { ComboChartProps } from './comboChartTypes.ts'

// Recharts loads with the chart only, never in the entry chunk.
const ComboChart = lazy(() => import('./ComboChart.tsx').then((m) => ({ default: m.ComboChart })))

type Props<T extends Record<string, unknown>> = {
  title: string
  /** Visible text summary: the chart is not the only way to read the numbers. */
  summary: string
  chart: ComboChartProps
  rows: T[]
  columns: TableColumn<T>[]
  rowKey: (row: T) => string
}

/** A titled chart with a written summary and the same data as a screen-reader table. */
export function ChartFigure<T extends Record<string, unknown>>({
  title,
  summary,
  chart,
  rows,
  columns,
  rowKey,
}: Props<T>) {
  return (
    <VStack gap={3}>
      <Heading level={3} accessibilityLevel={2}>
        {title}
      </Heading>
      <Text type="body" color="secondary">
        {summary}
      </Text>
      <Suspense fallback={<PageLoading />}>
        <ComboChart {...chart} />
      </Suspense>
      <VisuallyHidden as="div">
        <Table<T> data={rows} columns={columns} idKey={rowKey} aria-label={`${title}: ${t('chart.table')}`} />
      </VisuallyHidden>
    </VStack>
  )
}
