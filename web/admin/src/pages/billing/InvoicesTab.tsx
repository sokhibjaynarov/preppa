import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Grid } from '@astryxdesign/core/Grid'
import { VStack } from '@astryxdesign/core/Layout'
import { Selector } from '@astryxdesign/core/Selector'
import { Text } from '@astryxdesign/core/Text'
import { useState } from 'react'
import { useInvoices } from '../../api/billing.ts'
import { INVOICE_FILTERS, type InvoiceListQuery } from '../../api/types.ts'
import { PagedList } from '../../components/PagedList.tsx'
import { formatMonth } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { useUrlUpdate, type UrlChanges } from '../../routing/useUrlUpdate.ts'
import { urlNumber } from '../../routing/urlValues.ts'
import { InvoiceDialog, InvoicesTable, type InvoiceAction } from './InvoicesTable.tsx'
import { recentPeriods } from './periods.ts'

/** Filters live in the URL (`?tab=fakturalar&status=overdue&period=2026-11&page=2`). */
export function InvoicesTab() {
  const [params, update] = useUrlUpdate()
  const status = INVOICE_FILTERS.find((value) => value === params.get('status'))
  const period = params.get('period') ?? undefined
  const page = urlNumber(params.get('page')) ?? 1
  const query: InvoiceListQuery = { status, period, page }
  const invoices = useInvoices(query)
  const hasFilters = status !== undefined || period !== undefined
  const filter = (changes: UrlChanges) => update({ ...changes, page: null })
  const [action, setAction] = useState<InvoiceAction | null>(null)

  return (
    <VStack gap={4}>
      <Grid columns={{ minWidth: 200, repeat: 'fit' }} gap={3} role="search" aria-label={t('invoices.filters')}>
        <Selector
          label={t('invoices.filter.status')}
          placeholder={t('invoices.filter.any')}
          options={INVOICE_FILTERS.map((value) => ({ value, label: t(`invoices.filter.${value}`) }))}
          value={status ?? null}
          onChange={(value) => filter({ status: value })}
          hasClear
          width="100%"
        />
        <Selector
          label={t('invoices.filter.period')}
          placeholder={t('invoices.filter.any')}
          options={recentPeriods().map((value) => ({ value, label: formatMonth(value) }))}
          value={period ?? null}
          onChange={(value) => filter({ period: value })}
          hasClear
          width="100%"
        />
      </Grid>
      <PagedList
        query={invoices}
        page={page}
        onPageChange={(next, options) => update({ page: next === 1 ? null : next }, options)}
        empty={
          <EmptyState
            title={t('invoices.empty')}
            description={t(hasFilters ? 'invoices.emptyFiltered' : 'invoices.emptyDescription')}
            actions={
              hasFilters ? (
                <Button label={t('cooks.clearFilters')} variant="secondary" onClick={() => filter({ status: null, period: null })} />
              ) : undefined
            }
          />
        }
      >
        {(data) => (
          <>
            <Text type="supporting" color="secondary" aria-live="polite">
              {t('invoices.count', { count: data.total })}
            </Text>
            <InvoicesTable items={data.items} onAction={setAction} />
          </>
        )}
      </PagedList>
      <InvoiceDialog action={action} onClose={() => setAction(null)} />
    </VStack>
  )
}
