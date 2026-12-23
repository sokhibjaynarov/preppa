import { Badge } from '@astryxdesign/core/Badge'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Pagination } from '@astryxdesign/core/Pagination'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo } from 'react'
import { useAdminOrders } from '../../api/orders.ts'
import { MAX_ORDER_DAYS, ORDER_ADDRESS_KINDS, ORDER_PAID_FILTERS, ORDER_STATUSES, type AdminOrder } from '../../api/types.ts'
import { dateRangeError } from '../../components/dateRange.ts'
import { Page } from '../../components/Page.tsx'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDate, formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { orderMethodLabel, orderPaidLabel, orderStatusLabel, orderStatusVariant } from '../../i18n/labels.ts'
import { useUrlUpdate } from '../../routing/useUrlUpdate.ts'
import { urlChoice, urlDate, urlNumber, type IsoDate } from '../../routing/urlValues.ts'
import { OrderFilters, type OrderFilterValues } from './OrderFilters.tsx'

const PAGE_SIZE = 50
const DAY = 86_400_000

type Row = AdminOrder & Record<string, unknown>

function isoDay(date: Date): IsoDate {
  return date.toISOString().slice(0, 10) as IsoDate
}

/** The last 7 Tashkent days (UTC+5 all year), today included. */
function defaultRange(now: Date = new Date()): Pick<OrderFilterValues, 'from' | 'to'> {
  const today = new Date(now.getTime() + 5 * 3_600_000)
  return { from: isoDay(new Date(today.getTime() - 6 * DAY)), to: isoDay(today) }
}

/** The filters and page from the URL; unknown values are ignored. */
function useOrderParams() {
  const [params, update] = useUrlUpdate()
  const range = defaultRange()
  const filters: OrderFilterValues = {
    from: urlDate(params.get('from')) ?? range.from,
    to: urlDate(params.get('to')) ?? range.to,
    cookId: urlNumber(params.get('cookId')),
    status: urlChoice(ORDER_STATUSES, params.get('status')),
    paid: urlChoice(ORDER_PAID_FILTERS, params.get('paid')),
    addressKind: urlChoice(ORDER_ADDRESS_KINDS, params.get('addressKind')),
  }
  return {
    filters,
    page: urlNumber(params.get('page')) ?? 1,
    setFilters: (changes: Partial<OrderFilterValues>, options?: { replace?: boolean }) =>
      update({ ...changes, page: null }, options),
    setPage: (page: number) => update({ page: page === 1 ? null : page }),
  }
}

function columns(): TableColumn<Row>[] {
  return [
    { key: 'menuDate', header: t('orders.col.date'), width: pixel(130), renderCell: (order) => formatDate(order.menuDate) },
    {
      key: 'cookName',
      header: t('orders.col.cook'),
      width: proportional(2, { minWidth: 140 }),
      renderCell: (order) => <Link href={`/cooks/${order.cookId}`}>{order.cookName}</Link>,
    },
    {
      key: 'addressName',
      header: t('orders.col.address'),
      width: proportional(2, { minWidth: 140 }),
      renderCell: (order) => {
        if (order.addressKind === 'pickup') return t('orders.kind.pickup')
        return order.addressKind === 'personal' ? t('orders.personal') : (order.addressName ?? '—')
      },
    },
    { key: 'customerName', header: t('orders.col.customer'), width: proportional(2, { minWidth: 120 }) },
    {
      key: 'total',
      header: t('orders.col.total'),
      width: pixel(130),
      align: 'end',
      renderCell: (order) => <Text hasTabularNumbers>{formatMoney(order.total)}</Text>,
    },
    {
      key: 'status',
      header: t('orders.col.status'),
      width: pixel(160),
      renderCell: (order) => <Badge variant={orderStatusVariant(order.status)} label={orderStatusLabel(order.status)} />,
    },
    { key: 'paidStatus', header: t('orders.col.paid'), width: pixel(120), renderCell: (order) => orderPaidLabel(order.paidStatus) },
    { key: 'paymentMethod', header: t('orders.col.method'), width: pixel(100), renderCell: (order) => orderMethodLabel(order.paymentMethod) },
  ]
}

/** "Buyurtmalar": every cook's orders by menu date. Support reads it too: no phone, no personal address. */
export function OrdersPage() {
  const { filters, page, setFilters, setPage } = useOrderParams()
  const rangeError = dateRangeError(filters.from, filters.to, MAX_ORDER_DAYS)
  const query = useAdminOrders({ ...filters, page }, { enabled: rangeError === undefined })
  const rows = useMemo<Row[]>(() => (query.data?.items ?? []).map((item) => ({ ...item })), [query.data])
  const isFiltered =
    filters.cookId !== undefined || filters.status !== undefined || filters.paid !== undefined || filters.addressKind !== undefined

  return (
    <Page label={t('orders.title')}>
      <Heading level={1}>{t('orders.title')}</Heading>
      <VStack gap={4}>
        <OrderFilters values={filters} rangeError={rangeError} onChange={setFilters} />
        {rangeError === undefined && (
          <QueryView query={query}>
            {(data) =>
              data.items.length === 0 ? (
                <EmptyState
                  title={t('orders.empty')}
                  description={t(isFiltered ? 'orders.emptyFiltered' : 'orders.emptyDescription')}
                  headingLevel={4}
                  isCompact
                />
              ) : (
                <VStack gap={3}>
                  <HStack gap={4} wrap="wrap" aria-live="polite">
                    <Text type="supporting" color="secondary">
                      {t('orders.count', { count: data.total })}
                    </Text>
                    <Text type="supporting" color="secondary" hasTabularNumbers>
                      {t('orders.sum', { amount: formatMoney(data.sum) })}
                    </Text>
                  </HStack>
                  <Table<Row> data={rows} columns={columns()} idKey="id" hasHover aria-label={t('orders.table')} />
                  {data.total > PAGE_SIZE && (
                    <Pagination page={page} totalItems={data.total} pageSize={PAGE_SIZE} onChange={setPage} />
                  )}
                </VStack>
              )
            }
          </QueryView>
        )}
      </VStack>
    </Page>
  )
}
