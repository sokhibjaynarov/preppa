import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { RadioList, RadioListItem } from '@astryxdesign/core/RadioList'
import { Text } from '@astryxdesign/core/Text'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { useMarkInvoicePaid } from '../../api/billing.ts'
import { PAYMENT_METHODS, type InvoiceListItem, type PaymentMethod } from '../../api/types.ts'
import { formatMoney, formatMonth } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { paymentMethodLabel } from '../../i18n/labels.ts'
import { invoiceErrorText } from './invoiceErrors.ts'

type Props = {
  invoice: InvoiceListItem
  onClose: () => void
}

/** "To‘landi": the whole amount, only the method is chosen (decision 11). */
export function MarkPaidDialog({ invoice, onClose }: Props) {
  const markPaid = useMarkInvoicePaid()
  const showToast = useToast()
  const [method, setMethod] = useState<PaymentMethod>('card')

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (markPaid.isPending) return
    markPaid.mutate(
      { id: invoice.id, method },
      {
        onSuccess: () => {
          showToast({ body: t('invoice.paid.done'), uniqueID: `invoice-paid-${invoice.id}` })
          onClose()
        },
      },
    )
  }

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={480}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('invoice.paid.title')}>
        <DialogHeader title={t('invoice.paid.title')} onOpenChange={(open) => !open && onClose()} />
        <Text textWrap="pretty">
          {t('invoice.paid.description', {
            cook: invoice.cookName,
            period: formatMonth(invoice.periodStart),
            amount: formatMoney(invoice.amount),
          })}
        </Text>
        {markPaid.isError && <Banner status="error" title={invoiceErrorText(markPaid.error, 'paid')} />}
        <RadioList
          label={t('invoice.paid.method')}
          value={method}
          onChange={(value) => {
            const next = PAYMENT_METHODS.find((candidate) => candidate === value)
            if (next) setMethod(next)
          }}
          orientation="horizontal"
          isRequired
        >
          {PAYMENT_METHODS.map((value) => (
            <RadioListItem key={value} value={value} label={paymentMethodLabel(value)} />
          ))}
        </RadioList>
        <HStack gap={2} hAlign="end">
          <Button label={t('common.cancel')} variant="ghost" onClick={onClose} />
          <Button type="submit" label={t('invoice.paid.submit')} variant="primary" isLoading={markPaid.isPending} />
        </HStack>
      </VStack>
    </Dialog>
  )
}
