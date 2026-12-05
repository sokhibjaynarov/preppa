import { Badge } from '@astryxdesign/core/Badge'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { VStack } from '@astryxdesign/core/Layout'
import { Table } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo } from 'react'
import { useCookAddresses } from '../../api/cooks.ts'
import type { CookSharedAddress } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { formatNumber, orDash } from '../../format/format.ts'
import { withColumnFloor } from '../../components/tableColumns.ts'
import { t } from '../../i18n/index.ts'

type Row = CookSharedAddress & Record<string, unknown>

function numberCell(value: number) {
  return <Text hasTabularNumbers>{formatNumber(value)}</Text>
}

const columns = withColumnFloor<Row>([
  {
    key: 'name',
    header: t('addresses.col.name'),
    renderCell: (row) => (
      <VStack gap={1}>
        <Text>{row.name}</Text>
        {!row.active && <Badge variant="neutral" label={t('addresses.inactive')} />}
      </VStack>
    ),
  },
  { key: 'addressText', header: t('addresses.col.address'), renderCell: (row) => orDash(row.addressText) },
  {
    key: 'contact',
    header: t('addresses.col.contact'),
    renderCell: (row) =>
      row.contactName === null && row.contactPhone === null ? (
        '—'
      ) : (
        <VStack gap={1}>
          {row.contactName && <Text>{row.contactName}</Text>}
          {row.contactPhone && <Text type="supporting">{row.contactPhone}</Text>}
        </VStack>
      ),
  },
  { key: 'orders', header: t('addresses.col.orders'), align: 'end', renderCell: (row) => numberCell(row.orders) },
  { key: 'menus', header: t('addresses.col.menus'), align: 'end', renderCell: (row) => numberCell(row.menus) },
  { key: 'bonusReached', header: t('addresses.col.bonus'), align: 'end', renderCell: (row) => numberCell(row.bonusReached) },
  {
    key: 'bonusShare',
    header: t('addresses.col.share'),
    align: 'end',
    // Whole percent, rounded down (2/3 shows 66%); the epsilon keeps 0.29 * 100 from landing on 28.
    renderCell: (row) => <Text hasTabularNumbers>{`${Math.floor(row.bonusShare * 100 + 1e-9)}%`}</Text>,
  },
])

/** "Manzillar": the cook's shared addresses over the last 30 days; personal addresses only as two numbers. */
export function AddressesTab({ cookId }: { cookId: number }) {
  const query = useCookAddresses(cookId)
  const rows = useMemo<Row[]>(() => (query.data?.shared ?? []).map((row) => ({ ...row })), [query.data])

  if (query.isPending) return <PageLoading />
  if (query.isError) return <QueryError onRetry={() => void query.refetch()} />

  return (
    <VStack gap={4}>
      <Text color="secondary">{t('addresses.note')}</Text>
      <Table<Row>
        data={rows}
        columns={columns}
        idKey="id"
        hasHover
        aria-label={t('addresses.table')}
        emptyState={<EmptyState title={t('addresses.empty')} isCompact headingLevel={4} />}
      />
      <Text>
        {t('addresses.personal', {
          count: formatNumber(query.data.personalCount),
          orders: formatNumber(query.data.personalOrders),
        })}
      </Text>
    </VStack>
  )
}
