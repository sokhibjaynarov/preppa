import { Badge } from '@astryxdesign/core/Badge'
import { Collapsible } from '@astryxdesign/core/Collapsible'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Grid } from '@astryxdesign/core/Grid'
import { VStack } from '@astryxdesign/core/Layout'
import { Pagination } from '@astryxdesign/core/Pagination'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { Selector } from '@astryxdesign/core/Selector'
import { useMemo, useState } from 'react'
import { useAudit } from '../../api/audit.ts'
import type { AuditEntry } from '../../api/types.ts'
import { DateField } from '../../components/DateField.tsx'
import { dateRangeError } from '../../components/dateRange.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime, orDash } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { AUDIT_ACTIONS, auditActionLabel } from '../../i18n/labels.ts'
import { useUrlUpdate, type UrlChanges } from '../../routing/useUrlUpdate.ts'
import { urlChoice, urlDate, urlNumber } from '../../routing/urlValues.ts'
import { errorStatus } from '../cook/mutationErrors.ts'

const PAGE_SIZE = 50

type AuditRow = AuditEntry & { key: string } & Record<string, unknown>

function json(value: unknown): string {
  return JSON.stringify(value)
}

/** The before/after JSON is mounted only once the row is opened: a row stays one or two lines tall until then. */
function AuditDetails({ before, after }: { before: unknown; after: unknown }) {
  const [isOpen, setIsOpen] = useState(false)
  return (
    <Collapsible trigger={t('audit.col.details')} isOpen={isOpen} onOpenChange={setIsOpen}>
      {isOpen && (
        <VStack gap={1}>
          {before != null && <Text type="code">{`${t('audit.before')}: ${json(before)}`}</Text>}
          {after != null && <Text type="code">{`${t('audit.after')}: ${json(after)}`}</Text>}
        </VStack>
      )}
    </Collapsible>
  )
}

function columns(): TableColumn<AuditRow>[] {
  return [
    { key: 'createdAt', header: t('audit.col.time'), width: pixel(150), renderCell: (row) => formatDateTime(row.createdAt) },
    {
      key: 'actorType',
      header: t('audit.col.actor'),
      width: pixel(130),
      renderCell: (row) => (
        <VStack gap={1}>
          <Text>{row.actorType === 'courier' ? (row.courierName ?? t('audit.actor.courier')) : (row.actorName ?? t(`audit.actor.${row.actorType}`))}</Text>
          {row.actorName !== null || row.courierName !== null ? (
            <Text type="supporting" color="secondary">
              {t(`audit.actor.${row.actorType}`)}
            </Text>
          ) : null}
        </VStack>
      ),
    },
    { key: 'cookName', header: t('audit.col.cook'), width: pixel(140), renderCell: (row) => orDash(row.cookName) },
    {
      key: 'action',
      header: t('audit.col.action'),
      width: pixel(170),
      renderCell: (row) => (
        <VStack gap={1}>
          <Text>{auditActionLabel(row.action)}</Text>
          {row.impersonating && <Badge variant="info" label={t('audit.impersonating')} />}
        </VStack>
      ),
    },
    {
      key: 'entity',
      header: t('audit.col.entity'),
      width: pixel(120),
      renderCell: (row) => (row.entity === null ? '—' : row.entityId === null ? row.entity : `${row.entity} #${row.entityId}`),
    },
    { key: 'reason', header: t('audit.col.reason'), width: proportional(2, { minWidth: 160 }), renderCell: (row) => orDash(row.reason) },
    {
      key: 'after',
      header: t('audit.col.details'),
      width: proportional(2, { minWidth: 180 }),
      renderCell: (row) =>
        row.before == null && row.after == null ? (
          '—'
        ) : (
          <AuditDetails before={row.before} after={row.after} />
        ),
    },
  ]
}

/** Sorted by what the admin reads, not by code. */
function actionOptions() {
  return AUDIT_ACTIONS.map((value) => ({ value, label: auditActionLabel(value) })).sort((a, b) =>
    a.label.localeCompare(b.label),
  )
}

type Props = {
  /** Limits the list to one cook (the cook card's tab). */
  cookId?: number
  /** Shows the action and date range filters (the Audit log page). */
  hasFilters?: boolean
}

/** `audit_log`, newest first, 50 per page. Support never gets billing rows (the server drops them). */
export function AuditTable({ cookId, hasFilters = false }: Props) {
  const [params, updateUrl] = useUrlUpdate()
  // The cook card's tab has no filters, and its page number stays out of the card's URL.
  const [tabPage, setTabPage] = useState(1)
  const action = hasFilters ? (urlChoice(AUDIT_ACTIONS, params.get('action')) ?? '') : ''
  const from = hasFilters ? urlDate(params.get('from')) : undefined
  const to = hasFilters ? urlDate(params.get('to')) : undefined
  const page = hasFilters ? (urlNumber(params.get('page')) ?? 1) : tabPage
  const filter = (changes: UrlChanges) => updateUrl({ ...changes, page: null })
  const setPage = (next: number) => (hasFilters ? updateUrl({ page: next === 1 ? null : next }) : setTabPage(next))
  const rangeError = dateRangeError(from, to)
  const query = useAudit(
    { cookId, action: action === '' ? undefined : action, from, to, page },
    { enabled: rangeError === undefined },
  )
  const rows = useMemo<AuditRow[]>(
    () => (query.data?.items ?? []).map((item) => ({ ...item, key: String(item.id) })),
    [query.data],
  )
  const isFiltered = action !== '' || from !== undefined || to !== undefined

  return (
    <VStack gap={4}>
      {hasFilters && (
        <Grid columns={{ minWidth: 200, repeat: 'fit' }} gap={3} role="search" aria-label={t('audit.filters')}>
          <Selector
            label={t('audit.filter.action')}
            placeholder={t('audit.filter.anyAction')}
            options={actionOptions()}
            value={action === '' ? null : action}
            onChange={(value) => filter({ action: value })}
            hasClear
            width="100%"
          />
          <DateField
            label={t('audit.filter.from')}
            value={from}
            onChange={(value) => filter({ from: value })}
            hasClear
            width="100%"
          />
          <DateField
            label={t('audit.filter.to')}
            value={to}
            onChange={(value) => filter({ to: value })}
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
                title={t('audit.empty')}
                description={t(isFiltered ? 'audit.emptyFiltered' : 'audit.emptyDescription')}
                headingLevel={4}
                isCompact
              />
            ) : (
              <VStack gap={3}>
                <Text type="supporting" color="secondary" aria-live="polite">
                  {t('audit.count', { count: data.total })}
                </Text>
                <Table<AuditRow> data={rows} columns={columns()} idKey="key" hasHover aria-label={t('audit.table')} />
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
