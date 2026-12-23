import { Badge } from '@astryxdesign/core/Badge'
import { Button } from '@astryxdesign/core/Button'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useToast } from '@astryxdesign/core/Toast'
import { useMemo } from 'react'
import { useRemindInvoice } from '../../api/billing.ts'
import type { InvoiceListItem } from '../../api/types.ts'
import { formatInstantDate, formatMoney, formatMonth, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { invoiceStatusLabel, invoiceStatusVariant, paymentMethodLabel } from '../../i18n/labels.ts'
import { CancelInvoiceDialog } from './CancelInvoiceDialog.tsx'
import { invoiceErrorText } from './invoiceErrors.ts'
import { MarkPaidDialog } from './MarkPaidDialog.tsx'

type Row = InvoiceListItem & Record<string, unknown>

export type InvoiceAction = { kind: 'paid' | 'cancel'; invoice: InvoiceListItem }

type Props = {
  items: InvoiceListItem[]
  /** "To‘landi" or "Bekor qilish" was tapped: `InvoiceDialog` asks. */
  onAction: (action: InvoiceAction) => void
  /** The cook card hides the cook column. */
  hasCookColumn?: boolean
}

function Actions({ invoice, onAction }: { invoice: InvoiceListItem; onAction: Props['onAction'] }) {
  const remind = useRemindInvoice()
  const showToast = useToast()
  if (invoice.status !== 'pending') return null

  function handleRemind() {
    if (remind.isPending) return
    remind.mutate(invoice.id, {
      onSuccess: () => showToast({ body: t('invoice.remind.done'), uniqueID: `invoice-remind-${invoice.id}` }),
      onError: (error) =>
        showToast({ body: invoiceErrorText(error, 'remind'), type: 'error', uniqueID: `invoice-remind-${invoice.id}` }),
    })
  }

  return (
    <HStack
      gap={2}
      wrap="wrap"
      role="group"
      aria-label={t('invoice.actionsFor', { cook: invoice.cookName, period: formatMonth(invoice.periodStart) })}
    >
      <Button label={t('invoice.markPaid')} size="sm" variant="primary" onClick={() => onAction({ kind: 'paid', invoice })} />
      <Button label={t('invoice.remind')} size="sm" variant="secondary" isLoading={remind.isPending} onClick={handleRemind} />
      <Button label={t('invoice.cancel')} size="sm" variant="ghost" onClick={() => onAction({ kind: 'cancel', invoice })} />
    </HStack>
  )
}

/** Invoices with what each amount is made of, the "muddati o‘tgan" mark and the owner's actions on pending ones. */
export function InvoicesTable({ items, onAction, hasCookColumn = true }: Props) {
  const rows = useMemo<Row[]>(() => items.map((item) => ({ ...item })), [items])

  const columns = useMemo<TableColumn<Row>[]>(
    () => [
      ...(hasCookColumn
        ? [
            {
              key: 'cookName',
              header: t('invoices.col.cook'),
              width: proportional(2, { minWidth: 140 }),
              renderCell: (invoice: Row) => <Link href={`/cooks/${invoice.cookId}?tab=billing`}>{invoice.cookName}</Link>,
            },
          ]
        : []),
      {
        key: 'periodStart',
        header: t('invoices.col.period'),
        width: pixel(110),
        renderCell: (invoice) => formatMonth(invoice.periodStart),
      },
      {
        key: 'amount',
        header: t('invoices.col.amount'),
        width: pixel(150),
        align: 'end',
        renderCell: (invoice) => (
          <VStack gap={0} hAlign="end">
            <Text hasTabularNumbers weight="semibold">
              {formatMoney(invoice.amount)}
            </Text>
            <Text type="supporting" color="secondary" hasTabularNumbers>
              {t('invoices.breakdown', {
                monthly: formatNumber(invoice.monthlyPrice),
                orders: formatNumber(invoice.orderCount),
                perOrder: formatNumber(invoice.perOrderPrice),
              })}
            </Text>
          </VStack>
        ),
      },
      {
        key: 'status',
        header: t('invoices.col.status'),
        width: pixel(130),
        renderCell: (invoice) => <Badge variant={invoiceStatusVariant(invoice)} label={invoiceStatusLabel(invoice)} />,
      },
      {
        key: 'dueAt',
        header: t('invoices.col.due'),
        width: pixel(130),
        renderCell: (invoice) => formatInstantDate(invoice.dueAt),
      },
      {
        key: 'paidAt',
        header: t('invoices.col.paid'),
        width: pixel(140),
        renderCell: (invoice) =>
          invoice.paidAt === null
            ? '—'
            : `${formatInstantDate(invoice.paidAt)}${invoice.method ? `, ${paymentMethodLabel(invoice.method)}` : ''}`,
      },
      {
        key: 'actions',
        header: t('invoices.col.actions'),
        width: proportional(2, { minWidth: 160 }),
        renderCell: (invoice) => <Actions invoice={invoice} onAction={onAction} />,
      },
    ],
    [hasCookColumn, onAction],
  )

  return <Table<Row> data={rows} columns={columns} idKey="id" hasHover density="balanced" aria-label={t('invoices.table')} />
}

/**
 * The question of an invoice action. The page keeps it, not the table: a refusal reads the list again, and when that
 * leaves the list without rows the table goes, but the words must stay.
 */
export function InvoiceDialog({ action, onClose }: { action: InvoiceAction | null; onClose: () => void }) {
  if (action === null) return null
  if (action.kind === 'paid') return <MarkPaidDialog invoice={action.invoice} onClose={onClose} />
  return <CancelInvoiceDialog invoice={action.invoice} onClose={onClose} />
}
