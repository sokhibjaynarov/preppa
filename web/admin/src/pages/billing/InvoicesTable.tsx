import { Badge } from '@astryxdesign/core/Badge'
import { Button } from '@astryxdesign/core/Button'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useToast } from '@astryxdesign/core/Toast'
import { useMemo, useState } from 'react'
import { useRemindInvoice } from '../../api/billing.ts'
import type { InvoiceListItem } from '../../api/types.ts'
import { formatInstantDate, formatMoney, formatMonth, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { invoiceStatusLabel, invoiceStatusVariant, paymentMethodLabel } from '../../i18n/labels.ts'
import { CancelInvoiceDialog } from './CancelInvoiceDialog.tsx'
import { invoiceErrorText } from './invoiceErrors.ts'
import { MarkPaidDialog } from './MarkPaidDialog.tsx'

type Row = InvoiceListItem & Record<string, unknown>

type Dialog = { kind: 'paid' | 'cancel'; invoice: InvoiceListItem } | null

type Props = {
  items: InvoiceListItem[]
  /** The cook card hides the cook column. */
  hasCookColumn?: boolean
}

function Actions({ invoice, onOpen }: { invoice: InvoiceListItem; onOpen: (dialog: Dialog) => void }) {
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
      <Button label={t('invoice.markPaid')} size="sm" variant="primary" onClick={() => onOpen({ kind: 'paid', invoice })} />
      <Button label={t('invoice.remind')} size="sm" variant="secondary" isLoading={remind.isPending} onClick={handleRemind} />
      <Button label={t('invoice.cancel')} size="sm" variant="ghost" onClick={() => onOpen({ kind: 'cancel', invoice })} />
    </HStack>
  )
}

/** Invoices with what each amount is made of, the "muddati o‘tgan" mark and the owner's actions on pending ones. */
export function InvoicesTable({ items, hasCookColumn = true }: Props) {
  const [dialog, setDialog] = useState<Dialog>(null)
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
        renderCell: (invoice) => <Actions invoice={invoice} onOpen={setDialog} />,
      },
    ],
    [hasCookColumn],
  )

  return (
    <>
      <Table<Row> data={rows} columns={columns} idKey="id" hasHover density="balanced" aria-label={t('invoices.table')} />
      {dialog?.kind === 'paid' && <MarkPaidDialog invoice={dialog.invoice} onClose={() => setDialog(null)} />}
      {dialog?.kind === 'cancel' && <CancelInvoiceDialog invoice={dialog.invoice} onClose={() => setDialog(null)} />}
    </>
  )
}
