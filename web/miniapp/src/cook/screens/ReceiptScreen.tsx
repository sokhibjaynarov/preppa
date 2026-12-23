import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import type { CookReceipt, CookReceipts } from '../../api/types.ts'
import { dateTime, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { placeName } from '../../ui/address.ts'
import { StatusPill } from '../../ui/display.tsx'
import { ReceiptImage } from '../../ui/ReceiptImage.tsx'
import { Alert, Button, Confirm, ErrorText, LoadError, Loading, Screen, Section, TextArea } from '../../ui/ui.tsx'
import { amountChangedText } from '../amountChanged.ts'
import { useImpersonation, useReadOnly } from '../impersonation.ts'
import { keys, lastError, useReceipts, useSave } from '../queries.ts'
import { useApi } from '../routes.ts'
import { receiptTone, statusTone } from './orderTones.ts'

/** The longest reason the server keeps (and sends to the customer). */
const maxReason = 200

/**
 * "Chek" (step 16): the receipt the customer sent for a card order, to check against the bank app and accept or turn
 * down. Accepting pays the order (after the close; before it, at the close); a reason goes to the customer as written.
 * What is accepted is the amount on the screen: when the order changed meanwhile the server refuses, and the cook is
 * asked again about the new one.
 * The image is the cook's only: an admin acting as the cook sees the receipt's state, never the picture.
 */
export function ReceiptScreen({ orderId, menuId }: { orderId: number; menuId: number }) {
  const api = useApi()
  const client = useQueryClient()
  const readOnly = useReadOnly()
  const impersonating = useImpersonation() !== null
  const receipts = useReceipts(orderId)
  const [reason, setReason] = useState('')
  const refresh = [keys.receipts(orderId), keys.orders(menuId), keys.summary(menuId), keys.today, keys.customers, ['customer-debt']]
  /** The refusals that say the receipt or its order is not what this screen shows any more. */
  const staleOn = ['amount_changed', 'receipt_confirmed', 'receipt_rejected', 'order_cancelled']
  const show = (result: CookReceipts) => client.setQueryData(keys.receipts(orderId), result)
  const confirm = useSave(
    ({ receiptId, amount }: { receiptId: number; amount: number }) =>
      api.post<CookReceipts>(`/api/cook/orders/${orderId}/receipts/${receiptId}/confirm`, { amount } satisfies Api.ConfirmReceiptRequest),
    refresh,
    show,
    { done: 'receiptConfirmedPill', staleOn },
  )
  const reject = useSave(
    (receiptId: number) => api.post<CookReceipts>(`/api/cook/orders/${orderId}/receipts/${receiptId}/reject`, { reason: reason.trim() || null } satisfies Api.RejectReceiptRequest),
    refresh,
    (result) => {
      show(result)
      setReason('')
    },
    { done: 'receiptRejectedDone', staleOn },
  )

  const data = receipts.data
  const [latest, ...earlier] = data?.receipts ?? []
  const order = data?.order
  /** What accepting the receipt pays: the total, less what was already paid on the order after the close. */
  const left = order ? Math.max(0, order.total - order.paid) : 0
  const error = lastError(confirm, reject)
  const amountChanged = amountChangedText(error, confirm.variables?.amount ?? 0)
  const imagePath = (receipt: CookReceipt) => `/api/cook/orders/${orderId}/receipts/${receipt.id}/image`

  return (
    <Screen title={t('orderTitle', { id: String(orderId) })}>
      {receipts.isPending && <Loading />}
      <LoadError query={receipts} />
      {order && (
        <>
          <Section>
            <p className="mb-1">
              {order.customerName} · {placeName({ name: order.addressName, hidden: order.address?.hidden })}
            </p>
            <div className="flex flex-wrap gap-1.5">
              <StatusPill tone={order.status === 'cancelled' ? 'danger' : statusTone[order.status]}>{t(`order_${order.status}`)}</StatusPill>
              {latest && <StatusPill tone={receiptTone[latest.status]}>{t(`receiptStatus_${latest.status}`)}</StatusPill>}
            </div>
          </Section>
          <Section title={t('custCartItems')}>
            <ul className="mb-3 divide-y divide-tg-line">
              {order.items.map((item) => (
                <li key={item.menuItemId} className="flex justify-between gap-3 py-2">
                  <span className="min-w-0">
                    {item.name} × {item.qty}
                  </span>
                  <span className="shrink-0 font-semibold">{t('sum', { sum: money(item.lineTotal) })}</span>
                </li>
              ))}
            </ul>
            <p>{t('custPaymentLine', { payment: t(`pay_${order.paymentMethod}`) })}</p>
            <p className="mt-3 border-t border-tg-line pt-3 text-xl font-extrabold">{t('totalSum', { sum: money(order.total) })}</p>
            {order.paid > 0 && left > 0 && <p className="mt-1 font-semibold">{t('receiptLeft', { amount: t('sum', { sum: money(left) }) })}</p>}
          </Section>
          <Section title={t('receiptTitle')}>
            {!latest ? (
              <p>{t('receiptNone')}</p>
            ) : (
              <>
                <p className="mb-2 text-sm">{t('receiptSentAt', { time: dateTime(latest.createdAt) })}</p>
                <Facts receipt={latest} total={order.total} />
                {impersonating ? (
                  <p className="mb-3 rounded-card bg-tg-bg px-4 py-6 text-center text-sm text-tg-hint">{t('receiptImageHidden')}</p>
                ) : (
                  <div className="mb-3">
                    <ReceiptImage api={api} path={imagePath(latest)} alt={t('receiptTitle')} />
                  </div>
                )}
                {latest.status === 'rejected' && latest.rejectReason && <Alert text={t('receiptRejectedReason', { reason: latest.rejectReason })} />}
                {latest.rejectedBySystem && <p className="mb-3 text-sm text-tg-hint">{t('receiptRejectedBySystem')}</p>}
                {latest.status === 'pending' && !readOnly && order.status !== 'cancelled' && (
                  <>
                    <TextArea label={t('receiptRejectReason')} placeholder={t('receiptRejectPlaceholder')} maxLength={maxReason} value={reason} onChange={setReason} />
                    <div className="grid grid-cols-1 gap-2">
                      {/* Another amount is another question: it starts again from its first step. */}
                      <Confirm
                        key={left}
                        label={t('receiptConfirm')}
                        confirmLabel={t('receiptConfirmQuestion')}
                        hint={t('receiptConfirmHint')}
                        tone="neutral"
                        primary
                        busy={confirm.isPending}
                        onConfirm={() => confirm.mutate({ receiptId: latest.id, amount: left })}
                      />
                      <Button variant="danger" block busy={reject.isPending} onClick={() => reject.mutate(latest.id)}>
                        {t('receiptReject')}
                      </Button>
                    </div>
                    {amountChanged ? <Alert text={amountChanged} /> : <ErrorText error={error} />}
                  </>
                )}
              </>
            )}
          </Section>
          {earlier.length > 0 && (
            <Section title={t('receiptHistory')} labelled>
              <ul className="divide-y divide-tg-line">
                {earlier.map((receipt) => (
                  <li key={receipt.id} className="py-2">
                    <div className="flex flex-wrap items-center gap-2">
                      <StatusPill tone={receiptTone[receipt.status]}>{t(`receiptStatus_${receipt.status}`)}</StatusPill>
                      <span className="text-sm">{dateTime(receipt.createdAt)}</span>
                    </div>
                    {receipt.rejectReason && <p className="mt-1 text-sm">{t('receiptRejectedReason', { reason: receipt.rejectReason })}</p>}
                    {receipt.rejectedBySystem && <p className="mt-1 text-sm text-tg-hint">{t('receiptRejectedBySystem')}</p>}
                  </li>
                ))}
              </ul>
            </Section>
          )}
        </>
      )}
    </Screen>
  )
}

/** What to check against the bank app: a total changed since the receipt was sent, and a card changed since. */
function Facts({ receipt, total }: { receipt: CookReceipt; total: number }) {
  const notes: string[] = []
  if (receipt.amountChanged) notes.push(t('receiptAmountChanged', { old: money(receipt.amountAtUpload), new: money(total) }))
  else notes.push(t('receiptSum', { sum: money(receipt.amountAtUpload) }))
  if (receipt.cardChanged && receipt.cardLast4) notes.push(t('receiptCardChanged', { last4: receipt.cardLast4 }))
  return (
    <ul className="mb-3 grid gap-1">
      {notes.map((note, index) => (
        <li
          key={note}
          className={index === 0 && !receipt.amountChanged ? 'text-sm' : 'rounded-control bg-warning/15 px-3 py-2 text-sm font-semibold text-warning'}
        >
          {note}
        </li>
      ))}
    </ul>
  )
}
