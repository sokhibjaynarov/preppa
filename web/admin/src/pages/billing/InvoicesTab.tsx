import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Grid } from '@astryxdesign/core/Grid'
import { VStack } from '@astryxdesign/core/Layout'
import { Pagination } from '@astryxdesign/core/Pagination'
import { Selector } from '@astryxdesign/core/Selector'
import { Text } from '@astryxdesign/core/Text'
import { useSearchParams } from 'react-router'
import { useInvoices } from '../../api/billing.ts'
import { INVOICE_FILTERS, type InvoiceListQuery } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { formatMonth } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { InvoicesTable } from './InvoicesTable.tsx'
import { recentPeriods } from './periods.ts'

/** Filters live in the URL (`?tab=fakturalar&status=overdue&period=2026-11&page=2`). */
export function InvoicesTab() {
  const [searchParams, setSearchParams] = useSearchParams()
  const status = INVOICE_FILTERS.find((value) => value === searchParams.get('status'))
  const period = searchParams.get('period') ?? undefined
  const page = Math.max(1, Number(searchParams.get('page')) || 1)
  const query: InvoiceListQuery = { status, period, page }
  const invoices = useInvoices(query)
  const hasFilters = status !== undefined || period !== undefined

  function update(changes: Record<string, string | null>) {
    setSearchParams((previous) => {
      const next = new URLSearchParams(previous)
      for (const [key, value] of Object.entries(changes)) {
        if (value === null || value === '') next.delete(key)
        else next.set(key, value)
      }
      if (!('page' in changes)) next.delete('page')
      return next
    })
  }

  return (
    <VStack gap={4}>
      <Grid columns={{ minWidth: 200, repeat: 'fit' }} gap={3} role="search" aria-label={t('invoices.filters')}>
        <Selector
          label={t('invoices.filter.status')}
          placeholder={t('invoices.filter.any')}
          options={INVOICE_FILTERS.map((value) => ({ value, label: t(`invoices.filter.${value}`) }))}
          value={status ?? null}
          onChange={(value) => update({ status: value })}
          hasClear
          width="100%"
        />
        <Selector
          label={t('invoices.filter.period')}
          placeholder={t('invoices.filter.any')}
          options={recentPeriods().map((value) => ({ value, label: formatMonth(value) }))}
          value={period ?? null}
          onChange={(value) => update({ period: value })}
          hasClear
          width="100%"
        />
      </Grid>
      {invoices.isPending ? (
        <PageLoading />
      ) : invoices.isError ? (
        <QueryError onRetry={() => void invoices.refetch()} />
      ) : invoices.data.items.length === 0 ? (
        <EmptyState
          title={t('invoices.empty')}
          description={t(hasFilters ? 'invoices.emptyFiltered' : 'invoices.emptyDescription')}
          actions={
            hasFilters ? (
              <Button label={t('cooks.clearFilters')} variant="secondary" onClick={() => update({ status: null, period: null })} />
            ) : undefined
          }
        />
      ) : (
        <VStack gap={3}>
          <Text type="supporting" color="secondary" aria-live="polite">
            {t('invoices.count', { count: invoices.data.total })}
          </Text>
          <InvoicesTable items={invoices.data.items} />
          {invoices.data.total > invoices.data.pageSize && (
            <Pagination
              page={invoices.data.page}
              totalItems={invoices.data.total}
              pageSize={invoices.data.pageSize}
              onChange={(next) => update({ page: next > 1 ? String(next) : null })}
            />
          )}
        </VStack>
      )}
    </VStack>
  )
}
