import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Grid } from '@astryxdesign/core/Grid'
import { VStack } from '@astryxdesign/core/Layout'
import { Pagination } from '@astryxdesign/core/Pagination'
import { Table, proportional } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useMemo, useState } from 'react'
import { useBotErrors } from '../../api/monitoring.ts'
import type { BotError } from '../../api/types.ts'
import { DateField } from '../../components/DateField.tsx'
import { dateRangeError } from '../../components/dateRange.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime, orDash } from '../../format/format.ts'
import { withColumnFloor } from '../../components/tableColumns.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus } from '../cook/mutationErrors.ts'

const PAGE_SIZE = 50

type IsoDate = `${number}${number}${number}${number}-${number}${number}-${number}${number}`

type ErrorRow = BotError & { key: string } & Record<string, unknown>

function columns() {
  return withColumnFloor<ErrorRow>([
    { key: 'createdAt', header: t('errors.col.time'), renderCell: (row) => formatDateTime(row.createdAt) },
    { key: 'cookName', header: t('errors.col.cook'), renderCell: (row) => row.cookName ?? t('errors.platform') },
    { key: 'botId', header: t('errors.col.bot') },
    { key: 'method', header: t('errors.col.method') },
    { key: 'errorCode', header: t('errors.col.code'), renderCell: (row) => (row.errorCode === null ? '—' : String(row.errorCode)) },
    { key: 'description', header: t('errors.col.description'), width: proportional(3, { minWidth: 260 }), renderCell: (row) => orDash(row.description) },
  ])
}

type Props = {
  /** Limits the list to one cook (the cook card's tab). */
  cookId?: number
  /** Shows the error code and date range filters (the monitoring page). */
  hasFilters?: boolean
  tableLabel?: string
}

/** `bot_errors`, newest first, 50 per page. */
export function BotErrorsPanel({ cookId, hasFilters = false, tableLabel = t('errors.table') }: Props) {
  const [code, setCode] = useState('')
  const [from, setFrom] = useState<IsoDate | undefined>()
  const [to, setTo] = useState<IsoDate | undefined>()
  const [page, setPage] = useState(1)
  const errorCode = /^\d{3}$/.test(code) ? Number(code) : undefined
  const rangeError = dateRangeError(from, to)
  const query = useBotErrors({ cookId, errorCode, from, to, page }, { enabled: rangeError === undefined })
  const rows = useMemo<ErrorRow[]>(
    () => (query.data?.items ?? []).map((item, index) => ({ ...item, key: `${item.createdAt}-${item.botId}-${index}` })),
    [query.data],
  )
  const isFiltered = errorCode !== undefined || from !== undefined || to !== undefined

  return (
    <VStack gap={4}>
      {hasFilters && (
        <Grid columns={{ minWidth: 200, repeat: 'fit' }} gap={3} role="search" aria-label={t('errors.filters')}>
          <TextInput
            label={t('errors.filter.code')}
            value={code}
            onChange={(value) => {
              setCode(value.trim())
              setPage(1)
            }}
            inputMode="numeric"
            autoComplete="off"
            width="100%"
          />
          <DateField
            label={t('errors.filter.from')}
            value={from}
            onChange={(value) => {
              setFrom(value)
              setPage(1)
            }}
            hasClear
            width="100%"
          />
          <DateField
            label={t('errors.filter.to')}
            value={to}
            onChange={(value) => {
              setTo(value)
              setPage(1)
            }}
            status={errorStatus(rangeError)}
            hasClear
            width="100%"
          />
        </Grid>
      )}
      {rangeError === undefined && (
        <QueryView query={query}>
          {(data) =>
            data.items.length === 0 ? (
              <EmptyState
                title={t('errors.empty')}
                description={t(isFiltered ? 'errors.emptyFiltered' : 'errors.emptyDescription')}
                headingLevel={4}
                isCompact
              />
            ) : (
              <VStack gap={3}>
                <Text type="supporting" color="secondary" aria-live="polite">
                  {t('errors.count', { count: data.total })}
                </Text>
                <Table<ErrorRow> data={rows} columns={columns()} idKey="key" hasHover aria-label={tableLabel} />
                {data.total > PAGE_SIZE && (
                  <Pagination page={page} totalItems={data.total} pageSize={PAGE_SIZE} onChange={setPage} />
                )}
              </VStack>
            )
          }
        </QueryView>
      )}
    </VStack>
  )
}
