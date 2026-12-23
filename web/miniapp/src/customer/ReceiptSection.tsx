import { useEffect, useRef, useState } from 'react'
import type { ChangeEvent } from 'react'
import type { CustomerOrder, CustomerReceipt } from '../api/customerTypes.ts'
import { useSave } from '../api/useSave.ts'
import { dateTime } from '../format.ts'
import { t } from '../i18n/index.ts'
import { StatusPill } from '../ui/display.tsx'
import type { PillTone } from '../ui/display.tsx'
import { Icon } from '../ui/Icon.tsx'
import { ReceiptImage } from '../ui/ReceiptImage.tsx'
import { shrinkPhoto } from '../ui/shrinkPhoto.ts'
import { sideBySide } from '../ui/tokens.ts'
import { Alert, Button, Section, Status } from '../ui/ui.tsx'
import { customerKeys } from './queries.ts'
import { useCustomerSession } from './routes.ts'
import { CustomerError } from './ui.tsx'

/** The formats the server takes; an iPhone turns a HEIC photo into JPEG for this list. */
const accept = 'image/jpeg,image/png,image/webp'
/** The server's limit, checked after the photo is made small: only what the phone could not shrink can still be refused. */
const maxBytes = 10 * 1024 * 1024

const pill: Record<CustomerReceipt['status'], { tone: PillTone; text: () => string }> = {
  pending: { tone: 'warning', text: () => t('receiptPendingPill') },
  confirmed: { tone: 'success', text: () => t('receiptConfirmedPill') },
  rejected: { tone: 'danger', text: () => t('receiptResend') },
}

type Picked = { file: File; url: string; requestId: string }

/**
 * "Chek rasmi" (step 16) on a card order: the customer photographs or picks the bank's receipt, looks at it, and sends
 * it; the cook accepts it or turns it down with a reason, and a turned-down receipt can be sent again (5 per order).
 * One picked file is one request id: a retry after a lost answer, or a second tap, creates no second receipt.
 */
export function ReceiptSection({ order }: { order: CustomerOrder }) {
  const { api, preview } = useCustomerSession()
  const camera = useRef<HTMLInputElement>(null)
  const gallery = useRef<HTMLInputElement>(null)
  const [picked, setPicked] = useState<Picked | null>(null)
  const [tooLarge, setTooLarge] = useState(false)
  const [preparing, setPreparing] = useState(false)
  const receipts = order.receipts ?? []
  const [latest, ...earlier] = receipts
  const attemptsLeft = order.receiptAttemptsLeft ?? 0
  const send = useSave(
    (chosen: Picked) => {
      const form = new FormData()
      form.append('file', chosen.file)
      form.append('clientRequestId', chosen.requestId)
      return api.postForm<CustomerReceipt>(`/api/customer/orders/${order.id}/receipts`, form)
    },
    [customerKeys.order(order.id), customerKeys.orders],
    () => setPicked(null),
  )

  // The preview's blob URL lives only while it is on screen.
  useEffect(() => () => void (picked && URL.revokeObjectURL(picked.url)), [picked])

  if (order.paymentMethod !== 'card' && receipts.length === 0) return null

  const open = !latest || latest.status === 'rejected'
  const canSend = open && attemptsLeft > 0 && order.status !== 'cancelled' && order.paymentMethod === 'card' && !preview
  const imagePath = (receipt: CustomerReceipt) => `/api/customer/orders/${order.id}/receipts/${receipt.id}/image`
  // The photo is made small on the phone first (a few hundred KB instead of megabytes, no GPS): see shrinkPhoto.
  const choose = async (event: ChangeEvent<HTMLInputElement>) => {
    const original = event.target.files?.[0]
    event.target.value = ''
    if (!original) return
    send.reset()
    setTooLarge(false)
    setPreparing(true)
    const file = await shrinkPhoto(original)
    setPreparing(false)
    if (file.size > maxBytes) {
      setTooLarge(true)
      return
    }
    setPicked({ file, url: URL.createObjectURL(file), requestId: globalThis.crypto.randomUUID() })
  }
  const onChoose = (event: ChangeEvent<HTMLInputElement>) => void choose(event)
  const pickers = (
    <>
      <input ref={camera} type="file" accept={accept} capture="environment" className="sr-only" tabIndex={-1} aria-label={t('receiptCamera')} onChange={onChoose} />
      <input ref={gallery} type="file" accept={accept} className="sr-only" tabIndex={-1} aria-label={t('receiptGallery')} onChange={onChoose} />
    </>
  )

  return (
    <Section title={t('receiptTitle')} labelled>
      {picked ? (
        <>
          <img src={picked.url} alt={t('receiptSelectedAlt')} className="mb-3 max-h-[60vh] w-full rounded-card object-contain" />
          <div className={`mb-3 ${sideBySide}`}>
            <Button onClick={() => gallery.current?.click()} disabled={send.isPending || preparing}>
              {t('receiptReplace')}
            </Button>
            <Button variant="danger" onClick={() => setPicked(null)} disabled={send.isPending}>
              {t('receiptRemove')}
            </Button>
          </div>
          <Button variant="primary" block busy={send.isPending} onClick={() => send.mutate(picked)}>
            {t('receiptSend')}
          </Button>
          <CustomerError error={send.error} onRetry={send.error ? () => send.mutate(picked) : undefined} />
          {pickers}
        </>
      ) : (
        <>
          {!latest && <p className="mb-3 text-sm text-tg-hint">{t('receiptIntro')}</p>}
          {latest?.status === 'pending' && <Status text={t('receiptSentWaiting')} />}
          {/* The card this receipt was sent for: the cook may have changed it since (SPEC "Karta cheki"). */}
          {latest?.status === 'pending' && latest.cardLast4 && (
            <p className="mb-3 text-sm text-tg-hint">
              {t('receiptSentToCard', { last4: latest.cardLast4 })}
              {latest.cardHolder && ` · ${latest.cardHolder}`}
            </p>
          )}
          {latest?.status === 'rejected' && (
            <Alert
              text={
                latest.rejectedBySystem
                  ? t('receiptRejectedBySystem')
                  : latest.rejectReason
                    ? t('receiptRejectedReason', { reason: latest.rejectReason })
                    : t('receiptRejectedAlert')
              }
            />
          )}
          {latest && (
            <>
              <p className="mb-3 flex flex-wrap items-center gap-1.5">
                <StatusPill tone={pill[latest.status].tone}>{pill[latest.status].text()}</StatusPill>
                <span className="text-sm text-tg-hint">{dateTime(latest.createdAt)}</span>
              </p>
              <div className="mb-3">
                <ReceiptImage api={api} path={imagePath(latest)} alt={t('receiptTitle')} dimmed={latest.status === 'rejected'} />
              </div>
            </>
          )}
          {!latest && canSend && (
            <button
              type="button"
              className="mb-3 grid min-h-36 w-full place-items-center rounded-card border-2 border-dashed border-tg-control text-tg-hint"
              onClick={() => gallery.current?.click()}
              aria-label={t('receiptAdd')}
            >
              <span className="grid justify-items-center gap-1 px-4 py-6 text-center">
                <Icon name="plus" size={32} />
                <span className="text-sm font-semibold">{t('receiptAdd')}</span>
              </span>
            </button>
          )}
          {canSend && (
            <>
              {tooLarge && <Alert text={t('code_too_large')} />}
              <div className={sideBySide}>
                <Button onClick={() => camera.current?.click()} disabled={preparing}>
                  {t('receiptCamera')}
                </Button>
                <Button onClick={() => gallery.current?.click()} disabled={preparing}>
                  {t('receiptGallery')}
                </Button>
              </div>
              {latest && <p className="mt-2 text-sm text-tg-hint">{t('receiptAttemptsLeft', { count: String(attemptsLeft) })}</p>}
              {pickers}
            </>
          )}
          {open && latest && attemptsLeft === 0 && order.status !== 'cancelled' && <p className="text-sm text-tg-hint">{t('receiptNoAttempts')}</p>}
        </>
      )}
      {earlier.length > 0 && (
        <div className="mt-4 border-t border-tg-line pt-3">
          <h3 className="mb-1 text-sm font-semibold text-tg-hint">{t('receiptHistory')}</h3>
          <ul className="divide-y divide-tg-line">
            {earlier.map((receipt) => (
              <li key={receipt.id} className="py-2">
                <span className="flex flex-wrap items-center gap-2">
                  <StatusPill tone={receipt.status === 'rejected' ? 'danger' : pill[receipt.status].tone}>
                    {receipt.status === 'rejected' ? t('receiptStatus_rejected') : pill[receipt.status].text()}
                  </StatusPill>
                  <span className="text-sm text-tg-hint">{dateTime(receipt.createdAt)}</span>
                </span>
                {receipt.rejectReason && <span className="mt-1 block text-sm">{t('receiptRejectedReason', { reason: receipt.rejectReason })}</span>}
                {receipt.rejectedBySystem && <span className="mt-1 block text-sm text-tg-hint">{t('receiptRejectedBySystem')}</span>}
              </li>
            ))}
          </ul>
        </div>
      )}
    </Section>
  )
}
