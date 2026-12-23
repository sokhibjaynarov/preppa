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
import { useUrlUpdate, type UrlChanges } from '../../routing/useUrlUpdate.ts'
import { urlDate, urlNumber } from '../../routing/urlValues.ts'
import { errorStatus } from '../cook/mutationErrors.ts'

const PAGE_SIZE = 50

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

/** Telegram's error codes have three digits; anything else is not a filter. */
function toErrorCode(text: string | null): number | undefined {
  return text !== null && /^[1-9]\d{2}$/.test(text) ? Number(text) : undefined
}

/** Only a whole code goes to the address; what is typed on the way to it stays in the field. */
function ErrorCodeInput({ code, onChange }: { code: number | undefined; onChange: (code: number | undefined) => void }) {
  const [text, setText] = useState(code === undefined ? '' : String(code))
  const [seen, setSeen] = useState(code)
  // The address changed under the field (the back button).
  if (code !== seen) {
    setSeen(code)
    if (code !== toErrorCode(text)) setText(code === undefined ? '' : String(code))
  }

  return (
    <TextInput
      label={t('errors.filter.code')}
      value={text}
      onChange={(value) => {
        const digits = value.replace(/\D/g, '').slice(0, 3)
        setText(digits)
        if (toErrorCode(digits) !== code) onChange(toErrorCode(digits))
      }}
      inputMode="numeric"
      autoComplete="off"
      width="100%"
    />
  )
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
  const [params, updateUrl] = useUrlUpdate()
  // The cook card's tab has no filters, and its page number stays out of the card's URL.
  const [tabPage, setTabPage] = useState(1)
  // Monitoring shows other lists next to this one: its names in the address say whose they are.
  const errorCode = hasFilters ? toErrorCode(params.get('errorCode')) : undefined
  const from = hasFilters ? urlDate(params.get('errorFrom')) : undefined
  const to = hasFilters ? urlDate(params.get('errorTo')) : undefined
  const page = hasFilters ? (urlNumber(params.get('errorPage')) ?? 1) : tabPage
  const filter = (changes: UrlChanges, options?: { replace?: boolean }) => updateUrl({ ...changes, errorPage: null }, options)
  const setPage = (next: number) => (hasFilters ? updateUrl({ errorPage: next === 1 ? null : next }) : setTabPage(next))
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
          <ErrorCodeInput code={errorCode} onChange={(value) => filter({ errorCode: value }, { replace: true })} />
          <DateField
            label={t('errors.filter.from')}
            value={from}
            onChange={(value) => filter({ errorFrom: value })}
            hasClear
            width="100%"
          />
          <DateField
            label={t('errors.filter.to')}
            value={to}
            onChange={(value) => filter({ errorTo: value })}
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
