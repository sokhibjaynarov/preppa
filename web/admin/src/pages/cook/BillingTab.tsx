import { Badge } from '@astryxdesign/core/Badge'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList'
import { useState } from 'react'
import { useInvoices } from '../../api/billing.ts'
import type { CookDetail } from '../../api/types.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatInstantDate, formatMoney } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel, cookStatusVariant } from '../../i18n/labels.ts'
import { InvoiceDialog, InvoicesTable, type InvoiceAction } from '../billing/InvoicesTable.tsx'

/** Owner only: the cook's plan, status, debt to the platform and invoices (`GET /api/admin/invoices?cookId=`). */
export function BillingTab({ cook }: { cook: CookDetail }) {
  const invoices = useInvoices({ cookId: cook.id })
  const [action, setAction] = useState<InvoiceAction | null>(null)
  const overdue = (invoices.data?.items ?? [])
    .filter((invoice) => invoice.status === 'pending' && invoice.overdue)
    .reduce((sum, invoice) => sum + invoice.amount, 0)

  return (
    <VStack gap={8}>
      <VStack gap={4} as="section" aria-labelledby="cook-billing-summary">
        <Heading level={3} accessibilityLevel={2} id="cook-billing-summary">
          {t('cookBilling.summary')}
        </Heading>
        <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
          <MetadataListItem label={t('cook.field.plan')}>{cook.planName ?? t('cooks.noPlan')}</MetadataListItem>
          <MetadataListItem label={t('cooks.col.status')}>
            <Badge variant={cookStatusVariant(cook.status)} label={cookStatusLabel(cook.status)} />
          </MetadataListItem>
          <MetadataListItem label={t('cook.field.trialEndsAt')}>{formatInstantDate(cook.trialEndsAt)}</MetadataListItem>
          <MetadataListItem label={t('cook.field.debt')}>{formatMoney(cook.platformDebt)}</MetadataListItem>
          <MetadataListItem label={t('cookBilling.overdue')}>{invoices.data ? formatMoney(overdue) : '—'}</MetadataListItem>
        </MetadataList>
      </VStack>
      <VStack gap={4} as="section" aria-labelledby="cook-billing-invoices">
        <Heading level={3} accessibilityLevel={2} id="cook-billing-invoices">
          {t('cookBilling.invoices')}
        </Heading>
        <QueryView query={invoices}>
          {(data) =>
            data.items.length === 0 ? (
              <EmptyState title={t('invoices.empty')} description={t('invoices.emptyDescription')} headingLevel={4} isCompact />
            ) : (
              <InvoicesTable items={data.items} onAction={setAction} hasCookColumn={false} />
            )
          }
        </QueryView>
        <InvoiceDialog action={action} onClose={() => setAction(null)} />
      </VStack>
    </VStack>
  )
}
