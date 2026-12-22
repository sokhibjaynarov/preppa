import { Badge } from '@astryxdesign/core/Badge'
import { HStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import {
  Table,
  pixel,
  proportional,
  useTableSortable,
  type TableColumn,
  type TableSortState,
} from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo } from 'react'
import { COOK_SORTS, type CookListItem, type CookSort, type SortDir } from '../../api/types.ts'
import { formatDateTime, formatInstantDate, formatMoney, formatNumber, orDash } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel, cookStatusVariant } from '../../i18n/labels.ts'
import { OwnerlessBadge } from './OwnerlessBadge.tsx'

type Row = CookListItem & Record<string, unknown>

function Figure({ children }: { children: string }) {
  return <Text hasTabularNumbers>{children}</Text>
}

function columns(): TableColumn<Row>[] {
  return [
    {
      key: 'name',
      header: t('cooks.col.name'),
      width: proportional(2, { minWidth: 160 }),
      sortable: { sortKey: 'name' },
      renderCell: (cook) => (
        <HStack gap={2} vAlign="center" wrap="wrap">
          <Link href={`/cooks/${cook.id}`}>{cook.name}</Link>
          {!cook.hasOwner && <OwnerlessBadge />}
        </HStack>
      ),
    },
    { key: 'phone', header: t('cooks.col.phone'), width: pixel(160), renderCell: (cook) => orDash(cook.phone) },
    { key: 'district', header: t('cooks.col.district'), width: pixel(140), renderCell: (cook) => orDash(cook.district) },
    {
      key: 'status',
      header: t('cooks.col.status'),
      width: pixel(150),
      sortable: { sortKey: 'status' },
      renderCell: (cook) => <Badge variant={cookStatusVariant(cook.status)} label={cookStatusLabel(cook.status)} />,
    },
    {
      key: 'plan',
      header: t('cooks.col.plan'),
      width: pixel(130),
      renderCell: (cook) => cook.planName ?? t('cooks.noPlan'),
    },
    {
      key: 'trialEndsAt',
      header: t('cooks.col.trialEndsAt'),
      width: pixel(150),
      sortable: { sortKey: 'trial_ends_at' },
      renderCell: (cook) => formatInstantDate(cook.trialEndsAt),
    },
    {
      key: 'orders7Days',
      header: t('cooks.col.orders7Days'),
      width: pixel(130),
      align: 'end',
      sortable: { sortKey: 'orders_7_days' },
      renderCell: (cook) => <Figure>{formatNumber(cook.orders7Days)}</Figure>,
    },
    {
      key: 'lastActivity',
      header: t('cooks.col.lastActivity'),
      width: pixel(190),
      sortable: { sortKey: 'last_activity' },
      renderCell: (cook) => formatDateTime(cook.lastActivity),
    },
    {
      key: 'activeStreak',
      header: t('cooks.col.streak'),
      width: pixel(130),
      align: 'end',
      sortable: { sortKey: 'streak' },
      renderCell: (cook) => <Figure>{formatNumber(cook.activeStreak)}</Figure>,
    },
    {
      key: 'platformDebt',
      header: t('cooks.col.debt'),
      width: pixel(150),
      align: 'end',
      sortable: { sortKey: 'debt' },
      renderCell: (cook) => <Figure>{formatMoney(cook.platformDebt)}</Figure>,
    },
  ]
}

type Props = {
  items: CookListItem[]
  sort: CookSort | undefined
  dir: SortDir | undefined
  onSortChange: (sort: CookSort, dir: SortDir) => void
}

/** Sorting is server-side: the headers show and change the URL's sort, the rows arrive sorted. */
export function CooksTable({ items, sort, dir, onSortChange }: Props) {
  const rows = useMemo<Row[]>(() => items.map((item) => ({ ...item })), [items])
  const sortState = useMemo<TableSortState<CookSort>>(
    () => [{ sortKey: sort ?? 'name', direction: dir === 'desc' ? 'descending' : 'ascending' }],
    [sort, dir],
  )
  const sortPlugin = useTableSortable<Row, CookSort>({
    sort: sortState,
    allowUnsortedState: false,
    onSortChange: (next) => {
      const entry = next[0]
      const key = COOK_SORTS.find((candidate) => candidate === entry?.sortKey)
      if (entry && key) onSortChange(key, entry.direction === 'descending' ? 'desc' : 'asc')
    },
  })

  return (
    <Table<Row>
      data={rows}
      columns={columns()}
      idKey="id"
      hasHover
      density="balanced"
      plugins={{ sort: sortPlugin }}
      aria-label={t('cooks.table')}
    />
  )
}
