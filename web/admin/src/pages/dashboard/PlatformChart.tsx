import type { TableColumn } from '@astryxdesign/core/Table'
import { useMemo } from 'react'
import type { PlatformDay } from '../../api/types.ts'
import { ChartFigure } from '../../charts/ChartFigure.tsx'
import { formatAverage, formatDate, formatMoney, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

type Row = PlatformDay & Record<string, unknown>

function columns(): TableColumn<Row>[] {
  return [
    { key: 'date', header: t('chart.date'), renderCell: (day) => formatDate(day.date) },
    { key: 'orders', header: t('chart.orders'), renderCell: (day) => formatNumber(day.orders) },
    { key: 'activeCooks', header: t('chart.activeCooks'), renderCell: (day) => formatNumber(day.activeCooks) },
    { key: 'gmv', header: t('chart.gmv'), renderCell: (day) => formatMoney(day.gmv) },
  ]
}

function summarize(days: PlatformDay[]): string {
  const orders = days.reduce((sum, day) => sum + day.orders, 0)
  const busiest = days.reduce<PlatformDay | null>((best, day) => (best && best.orders >= day.orders ? best : day), null)
  const avgActive = days.length === 0 ? 0 : days.reduce((sum, day) => sum + day.activeCooks, 0) / days.length
  return t('chart.platformSummary', {
    orders: formatNumber(orders),
    max: formatNumber(busiest?.orders ?? 0),
    date: busiest ? formatDate(busiest.date) : '—',
    avgActive: formatAverage(avgActive),
  })
}

/** 30 days of orders (bars) and active cooks (line). */
export function PlatformChart({ days }: { days: PlatformDay[] }) {
  const points = useMemo(
    () => days.map((day) => ({ date: day.date, bar: day.orders, line: day.activeCooks })),
    [days],
  )
  const rows = useMemo<Row[]>(() => days.map((day) => ({ ...day })), [days])

  return (
    <ChartFigure
      title={t('chart.platformTitle')}
      summary={summarize(days)}
      chart={{ data: points, barName: t('chart.orders'), lineName: t('chart.activeCooks') }}
      rows={rows}
      columns={columns()}
      rowKey={(row) => row.date}
    />
  )
}
