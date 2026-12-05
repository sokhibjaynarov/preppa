import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { TextArea } from '@astryxdesign/core/TextArea'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { useCancelInvoice } from '../../api/billing.ts'
import { MAX_CANCEL_REASON_LENGTH, type InvoiceListItem } from '../../api/types.ts'
import { formatMoney, formatMonth } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors } from '../cook/mutationErrors.ts'
import { invoiceErrorText } from './invoiceErrors.ts'

type Props = {
  invoice: InvoiceListItem
  onClose: () => void
}

/** Cancelling waives the month (a wrong invoice): a reason is required, it goes to the audit log. */
export function CancelInvoiceDialog({ invoice, onClose }: Props) {
  const cancel = useCancelInvoice()
  const showToast = useToast()
  const [reason, setReason] = useState('')
  const errors = fieldErrors(cancel.error)

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (cancel.isPending || reason.trim() === '') return
    cancel.mutate(
      { id: invoice.id, reason: reason.trim() },
      {
        onSuccess: () => {
          showToast({ body: t('invoice.cancel.done'), uniqueID: `invoice-cancelled-${invoice.id}` })
          onClose()
        },
      },
    )
  }

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={520}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('invoice.cancel.title')}>
        <DialogHeader title={t('invoice.cancel.title')} onOpenChange={(open) => !open && onClose()} />
        <Text textWrap="pretty">
          {t('invoice.cancel.description', {
            cook: invoice.cookName,
            period: formatMonth(invoice.periodStart),
            amount: formatMoney(invoice.amount),
          })}
        </Text>
        {cancel.isError && <Banner status="error" title={invoiceErrorText(cancel.error, 'cancel')} />}
        <TextArea
          label={t('invoice.cancel.reason')}
          value={reason}
          onChange={setReason}
          maxLength={MAX_CANCEL_REASON_LENGTH}
          htmlMaxLength={MAX_CANCEL_REASON_LENGTH}
          rows={3}
          status={errorStatus(errors.reason)}
          isRequired
          width="100%"
        />
        <HStack gap={2} hAlign="end">
          <Button label={t('common.close')} variant="ghost" onClick={onClose} />
          <Button
            type="submit"
            label={t('invoice.cancel.submit')}
            variant="destructive"
            isLoading={cancel.isPending}
            isDisabled={reason.trim() === ''}
          />
        </HStack>
      </VStack>
    </Dialog>
  )
}
