import { Card } from '@astryxdesign/core/Card'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Grid } from '@astryxdesign/core/Grid'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Table } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo, type ReactNode } from 'react'
import { useCookActivity } from '../../api/cooks.ts'
import type { ActivityDay, ActivityMenu, CookActivityResponse, TopDish } from '../../api/types.ts'
import { ChartFigure } from '../../charts/ChartFigure.tsx'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { formatDate, formatMoney, formatNumber } from '../../format/format.ts'
import { withColumnFloor } from '../../components/tableColumns.ts'
import { t } from '../../i18n/index.ts'
import { menuStatusLabel } from '../../i18n/labels.ts'

type DayRow = ActivityDay & Record<string, unknown>
type MenuRow = ActivityMenu & Record<string, unknown>
type DishRow = TopDish & Record<string, unknown>

const yesNo = (value: boolean) => t(value ? 'common.yes' : 'common.no')

const dayColumns = withColumnFloor<DayRow>([
  { key: 'date', header: t('chart.date'), renderCell: (day) => formatDate(day.date) },
  { key: 'orders', header: t('chart.orders'), renderCell: (day) => formatNumber(day.orders) },
  { key: 'gmv', header: t('chart.gmv'), renderCell: (day) => formatMoney(day.gmv) },
  { key: 'menuPublished', header: t('chart.menuPublished'), renderCell: (day) => yesNo(day.menuPublished) },
  { key: 'active', header: t('chart.activeDay'), renderCell: (day) => yesNo(day.active) },
])

const menuColumns = withColumnFloor<MenuRow>([
  { key: 'date', header: t('activity.col.date'), renderCell: (menu) => formatDate(menu.date) },
  { key: 'status', header: t('activity.col.status'), renderCell: (menu) => menuStatusLabel(menu.status) },
  {
    key: 'orders',
    header: t('activity.col.orders'),
    align: 'end',
    renderCell: (menu) => <Text hasTabularNumbers>{formatNumber(menu.orders)}</Text>,
  },
  {
    key: 'gmv',
    header: t('activity.col.gmv'),
    align: 'end',
    renderCell: (menu) => <Text hasTabularNumbers>{formatMoney(menu.gmv)}</Text>,
  },
])

const dishColumns = withColumnFloor<DishRow>([
  { key: 'name', header: t('activity.col.dish') },
  {
    key: 'qty',
    header: t('activity.col.qty'),
    align: 'end',
    renderCell: (dish) => <Text hasTabularNumbers>{formatNumber(dish.qty)}</Text>,
  },
  {
    key: 'revenue',
    header: t('activity.col.revenue'),
    align: 'end',
    renderCell: (dish) => <Text hasTabularNumbers>{formatMoney(dish.revenue)}</Text>,
  },
])

function Stat({ label, value }: { label: string; value: string }) {
  return (
    <Card>
      <VStack gap={1}>
        <Text type="supporting" color="secondary">
          {label}
        </Text>
        <Text type="display-3" hasTabularNumbers>
          {value}
        </Text>
      </VStack>
    </Card>
  )
}

function Section({ id, title, children }: { id: string; title: string; children: ReactNode }) {
  return (
    <VStack gap={3} as="section" aria-labelledby={id}>
      <Heading level={3} accessibilityLevel={2} id={id}>
        {title}
      </Heading>
      {children}
    </VStack>
  )
}

function ActivityContent({ activity }: { activity: CookActivityResponse }) {
  const points = useMemo(
    () => activity.days.map((day) => ({ date: day.date, bar: day.orders, line: day.gmv })),
    [activity.days],
  )
  const dayRows = useMemo<DayRow[]>(() => activity.days.map((day) => ({ ...day })), [activity.days])
  const menuRows = useMemo<MenuRow[]>(() => activity.menus.map((menu) => ({ ...menu })), [activity.menus])
  const dishRows = useMemo<DishRow[]>(
    () => activity.topDishes.map((dish) => ({ ...dish })),
    [activity.topDishes],
  )
  const activeDays = activity.days.filter((day) => day.active).length

  return (
    <VStack gap={8}>
      <Section id="activity-summary-heading" title={t('activity.period')}>
        <Grid columns={{ minWidth: 200, repeat: 'fit' }} gap={4}>
          <Stat label={t('activity.orders')} value={formatNumber(activity.orders)} />
          <Stat label={t('activity.gmv')} value={formatMoney(activity.gmv)} />
          <Stat label={t('activity.averageCheck')} value={formatMoney(activity.averageCheck)} />
          <Stat label={t('activity.uniqueCustomers')} value={formatNumber(activity.uniqueCustomers)} />
        </Grid>
      </Section>

      <ChartFigure
        title={t('chart.cookTitle')}
        summary={t('chart.cookSummary', {
          orders: formatNumber(activity.orders),
          gmv: formatMoney(activity.gmv),
          activeDays,
        })}
        chart={{
          data: points,
          barName: t('chart.orders'),
          lineName: t('chart.gmv'),
          formatLine: formatMoney,
        }}
        rows={dayRows}
        columns={dayColumns}
        rowKey={(row) => row.date}
      />

      <Section id="activity-menus-heading" title={t('activity.menus')}>
        <Table<MenuRow>
          data={menuRows}
          columns={menuColumns}
          idKey="id"
          hasHover
          aria-label={t('activity.menus')}
          emptyState={<EmptyState title={t('activity.menusEmpty')} isCompact headingLevel={4} />}
        />
      </Section>

      <Section id="activity-dishes-heading" title={t('activity.topDishes')}>
        <Table<DishRow>
          data={dishRows}
          columns={dishColumns}
          idKey="name"
          hasHover
          aria-label={t('activity.topDishes')}
          emptyState={<EmptyState title={t('activity.topDishesEmpty')} isCompact headingLevel={4} />}
        />
      </Section>
    </VStack>
  )
}

/** "Faollik": the last 30 days; loaded only when the tab is open. */
export function ActivityTab({ cookId }: { cookId: number }) {
  const activity = useCookActivity(cookId)

  if (activity.isPending) return <PageLoading />
  if (activity.isError) return <QueryError onRetry={() => void activity.refetch()} />
  return <ActivityContent activity={activity.data} />
}
