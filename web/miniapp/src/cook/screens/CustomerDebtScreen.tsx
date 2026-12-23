import { useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { NetworkError, refusedWith } from '../../api/client.ts'
import type * as Api from '../../api/contract.generated.ts'
import type { CustomerDebtDetail, PaymentRecorded, PaymentRequest } from '../../api/types.ts'
import { dateTime, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { addressDetails, addressTitle, placeName } from '../../ui/address.ts'
import { Hero, Stat } from '../../ui/display.tsx'
import { paidState, shortDate } from '../customerFormat.ts'
import { errorText, toNumber } from '../../ui/helpers.ts'
import { List, Row } from '../../ui/list.tsx'
import { StillOpen } from '../../ui/StillOpen.tsx'
import { Alert, Button, Confirm, ErrorText, Field, InlineRow, LoadError, Loading, Screen, Section, Segmented, Status } from '../../ui/ui.tsx'
import { useImpersonation } from '../impersonation.ts'
import { keys, useCustomerDebt, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'
import type { CookRoute } from '../routes.ts'

const som = (value: number) => t('sum', { sum: money(value) })

/** Digits only, at most 10 (the server caps a payment at 1 000 000 000). */
const digitsOf = (value: string) => value.replace(/\D/g, '').slice(0, 10)

const spaced = (digits: string) => (digits === '' ? '' : money(Number(digits)))

/**
 * `wrapValue`: the value is text that may be long (an address name, up to 100 characters), so it may shrink and wrap on
 * the right while the short label keeps its width. Money values keep `shrink-0` and never wrap.
 */
function Line({ label, value, sub, wrapValue = false }: { label: ReactNode; value: ReactNode; sub?: ReactNode; wrapValue?: boolean }) {
  return (
    <li className={`flex min-h-11 gap-3 px-4 py-3 ${wrapValue ? 'items-start' : 'items-center'}`}>
      <span className={wrapValue ? 'shrink-0' : 'min-w-0 flex-1'}>
        <span className="block">{label}</span>
        {sub && <span className="mt-0.5 block text-[13px] leading-snug">{sub}</span>}
      </span>
      <span className={`${wrapValue ? 'min-w-0 flex-1 text-right' : 'shrink-0'} font-semibold tabular-nums`}>{value}</span>
    </li>
  )
}

/** A refused payment in words, with the amount the server names: what is recorded already, or the most that can be paid. */
function paymentErrorText(error: Error): string {
  if (refusedWith(error, 'payment_already_recorded') && typeof error.body.amount === 'number') {
    return `${errorText(error)}: ${som(error.body.amount)}. ${t('paymentRecordedNext')}`
  }
  if (refusedWith(error, 'payment_exceeds_debt') && typeof error.body.maxAmount === 'number') {
    return `${errorText(error)}. ${t('paymentMax', { amount: money(error.body.maxAmount) })}`
  }
  return errorText(error)
}

/** One kind of money that waits on another screen, with the way to each place where the cook decides. */
function WaitingNote({ text, ways }: { text: string; ways: { label: string; to: CookRoute }[] }) {
  const navigation = useNavigation()
  return (
    <div role="note" className="mb-3 rounded-control bg-warning/10 px-4 py-3">
      <p>{text}</p>
      <div className="flex flex-wrap gap-x-4">
        {ways.map(({ label, to }, index) => (
          <Button key={index} variant="link" onClick={() => navigation.push(to)}>
            {label}
          </Button>
        ))}
      </div>
    </div>
  )
}

/**
 * What a courier took is confirmed on the courier screen of its menu, a transfer by accepting its receipt. Recorded here
 * as well, the same money would pay for two orders, so the form says it before the cook types.
 */
function WaitingMoney({ detail }: { detail: CustomerDebtDetail }) {
  const day = (iso: string) => shortDate(iso, { words: false })
  const receipts = detail.pendingReceipts ?? []
  return (
    <>
      {!!detail.pendingCourierCash && (
        <WaitingNote
          text={t('paymentCourierCash', { amount: som(detail.pendingCourierCash) })}
          ways={(detail.pendingCourierMenus ?? []).map(({ menuId, menuDate }) => ({ label: t('paymentCourierOpen', { date: day(menuDate) }), to: { name: 'courier', menuId } }))}
        />
      )}
      {receipts.length > 0 && (
        <WaitingNote
          text={t('paymentReceipt')}
          ways={receipts.map(({ orderId, menuId, menuDate, remaining }) => ({
            label: [t('paymentReceiptOpen', { date: day(menuDate) }), remaining > 0 && som(remaining)].filter(Boolean).join(' · '),
            to: { name: 'order-receipt', menuId, orderId },
          }))}
        />
      )}
    </>
  )
}

/**
 * Payment by total amount: the server spreads it over the oldest orders. The request id is kept until a payment is
 * recorded under it, also by a try whose answer was lost.
 */
function PaymentForm({ detail }: { detail: CustomerDebtDetail }) {
  const api = useApi()
  const [amount, setAmount] = useState('')
  const [method, setMethod] = useState<'cash' | 'card'>('cash')
  const [note, setNote] = useState('')
  const [result, setResult] = useState<string | null>(null)
  const requestId = useRef<string | null>(null)
  const payable = Math.min(Math.max(0, -detail.ledgerBalance), detail.unpaidOrders.reduce((sum, order) => sum + order.remaining, 0))
  const value = toNumber(amount) ?? 0

  const pay = useSave(
    () => {
      requestId.current ??= globalThis.crypto.randomUUID()
      return api.post<PaymentRecorded>(`/api/cook/customers/${detail.id}/payments`, {
        clientRequestId: requestId.current,
        amount: value,
        method,
        note: note.trim() || null,
      } satisfies PaymentRequest)
    },
    [keys.customerDebt(detail.id), keys.customerDebts],
    (paid) => {
      requestId.current = null
      setAmount('')
      setNote('')
      const settled = paid.allocations.filter((line) => line.settles).length
      const partial = paid.allocations.length - settled
      setResult(
        settled > 0 && partial > 0
          ? t('paymentResultBoth', { settled: String(settled), partial: String(partial) })
          : settled > 0
            ? t('paymentResultSettled', { settled: String(settled) })
            : t('paymentResultPartial'),
      )
    },
    {
      done: 'paymentSaved',
      staleOn: ['payment_already_recorded', 'payment_exceeds_debt'],
      failed: (error) => {
        if (!refusedWith(error, 'payment_already_recorded')) return
        // An earlier try was recorded although its answer was lost: what is typed next is another payment.
        requestId.current = null
        setAmount('')
        setNote('')
      },
    },
  )
  const submit = () => {
    if (value <= 0) return
    setResult(null)
    pay.mutate(undefined)
  }
  const label = value > 0 ? t('paymentSubmit', { amount: money(value) }) : t('paymentSubmitEmpty')
  const native = useMainButton(payable > 0 ? { text: label, onClick: submit, enabled: value > 0, loading: pay.isPending } : null)

  const failure = pay.error && <Alert text={paymentErrorText(pay.error)} />
  if (payable <= 0) {
    // Only the answer was lost: the payment is on the card by now, and "try again" would be untrue.
    if (pay.error instanceof NetworkError) return null
    return failure || (result ? <Status text={result} /> : null)
  }

  return (
    <Section title={t('paymentTitle')}>
      <WaitingMoney detail={detail} />
      <form
        onSubmit={(event) => {
          event.preventDefault()
          submit()
        }}
      >
        <InlineRow
          action={
            <Button onClick={() => setAmount(String(payable))} label={`${t('paymentAll')}: ${som(payable)}`}>
              {t('paymentAll')}
            </Button>
          }
        >
          <Field flush label={t('paymentAmount')} inputMode="numeric" autoComplete="off" placeholder={money(payable)} value={spaced(amount)} onChange={(event) => setAmount(digitsOf(event.target.value))} />
        </InlineRow>
        <div className="h-3" />
        <Segmented
          label={t('paymentMethod')}
          value={method}
          options={[
            { value: 'cash', label: t('pay_cash') },
            { value: 'card', label: t('pay_card') },
          ]}
          onChange={setMethod}
        />
        <Field label={t('paymentNote')} value={note} maxLength={200} onChange={(event) => setNote(event.target.value)} />
        {failure}
        <Status text={result} />
        {!native && (
          <Button variant="primary" type="submit" block disabled={value <= 0} busy={pay.isPending}>
            {label}
          </Button>
        )}
      </form>
    </Section>
  )
}

/** The unpaid sum, or why there is none. */
function unpaidText(detail: CustomerDebtDetail): string {
  switch (paidState(detail)) {
    case 'unpaid':
      return som(detail.debt)
    case 'none':
      return t('customerNoOrders')
    case 'waiting':
      return t('customerMenuOpen')
    case 'paid':
      return t('customerNoDebt')
  }
}

const methodKey = (method: string): MessageKey | null => (method === 'cash' ? 'pay_cash' : method === 'card' ? 'pay_card' : null)

/**
 * The customer card (SPEC "Oshpaz paneli" 8): the unpaid sum, unpaid orders, payment, personal addresses, payments, and at
 * the end erasing a phone customer's data.
 */
export function CustomerDebtScreen({ id }: { id: number }) {
  const card = useCustomerDebt(id)
  const detail = card.data

  return (
    <Screen title={detail?.firstName ?? t('customersTitle')}>
      {card.isPending && <Loading />}
      <LoadError query={card} />
      {detail && (
        <>
          <Hero label={t('customerDebtTotal')} value={unpaidText(detail)}>
            <Stat value={detail.orderCount} label={t('customerStatOrders')} />
            <Stat value={detail.lastOrderDate ? shortDate(detail.lastOrderDate) : '—'} label={t('customerStatLast')} />
          </Hero>
          <List label={t('customerContactTitle')}>
            {detail.phone && <Line label={t('customerPhoneLabel')} value={detail.phone.includes('*') ? detail.phone : <a className="inline-flex min-h-11 items-center text-tg-link" href={`tel:${detail.phone}`}>{detail.phone}</a>} />}
            {detail.addressName && <Line wrapValue label={t('customerAddressLabel')} value={detail.addressName} />}
            <Row>
              <span className="text-[13px] text-tg-hint">{detail.managedByCook ? t('customerKindPhone') : t('customerKindTelegram')}</span>
            </Row>
          </List>
          {detail.unpaidOrders.length > 0 && (
            <>
              <h2 className="mt-4 mb-2 text-lg font-bold">
                {t('customerUnpaidTitle')} · {detail.unpaidOrders.length}
              </h2>
              <List label={t('customerUnpaidTitle')}>
                {detail.unpaidOrders.map((order) => (
                  <Line
                    key={order.orderId}
                    label={shortDate(order.menuDate, { words: false })}
                    sub={order.paid > 0 ? t('customerUnpaidPart', { total: money(order.total), paid: money(order.paid) }) : undefined}
                    value={som(order.remaining)}
                  />
                ))}
              </List>
            </>
          )}
          <PaymentForm key={`pay-${detail.id}`} detail={detail} />
          {detail.addresses.length > 0 && (
            <>
              <h2 className="mt-4 mb-2 text-lg font-bold">{t('customerAddresses')}</h2>
              <List label={t('customerAddresses')}>
                {detail.addresses.map((address) => (
                  <AddressRow key={address.id} address={address} customerId={detail.id} removable={detail.managedByCook} />
                ))}
              </List>
            </>
          )}
          <h2 className="mt-4 mb-2 text-lg font-bold">{t('paymentsHistory')}</h2>
          {detail.payments.length === 0 ? (
            <p className="mb-3 text-sm text-tg-hint">{t('paymentsEmpty')}</p>
          ) : (
            <List label={t('paymentsHistory')}>
              {detail.payments.map((payment) => {
                const key = methodKey(payment.method)
                return (
                  <Line
                    key={payment.id}
                    label={key ? t(key) : payment.method}
                    sub={[dateTime(payment.createdAt), payment.note].filter(Boolean).join(' · ')}
                    value={som(payment.amount)}
                  />
                )
              })}
            </List>
          )}
          <ForgetCustomer detail={detail} />
        </>
      )}
    </Screen>
  )
}

/**
 * The cook erases the data of a phone customer; a Telegram customer does it themselves, at every cook at once. Not offered
 * to an admin acting as the cook, whom the server refuses.
 */
function ForgetCustomer({ detail }: { detail: CustomerDebtDetail }) {
  const api = useApi()
  const navigation = useNavigation()
  const impersonating = useImpersonation() !== null
  // Without the card's own key: it would be read once more, and is gone.
  const forget = useSave(() => api.post(`/api/cook/customers/${detail.id}/forget`), [keys.customers], navigation.back, { done: 'forgetCustomerDone' })

  if (impersonating) return null
  if (!detail.managedByCook) return <p className="text-sm text-tg-hint">{t('code_customer_has_telegram')}</p>
  return (
    <>
      <Confirm
        label={t('forgetCustomer')}
        compactLabel={t('forgetCustomer')}
        hint={t('forgetCustomerHint')}
        confirmLabel={t('removeAddressConfirm')}
        onConfirm={() => forget.mutate(undefined)}
        busy={forget.isPending}
      />
      {refusedWith(forget.error, 'forget_blocked') ? (
        <StillOpen ofCook blockers={(forget.error.body as Api.ForgetState).blockers} />
      ) : (
        <ErrorText error={forget.error} />
      )}
    </>
  )
}

/**
 * One personal address. The cook can remove a phone customer's (a Telegram customer keeps their own); not an admin
 * acting as the cook, whom the server refuses.
 */
function AddressRow({ address, customerId, removable }: { address: CustomerDebtDetail['addresses'][number]; customerId: number; removable: boolean }) {
  const api = useApi()
  const impersonating = useImpersonation() !== null
  const remove = useSave(
    () => api.post(`/api/cook/customers/${customerId}/addresses/${address.id}/deactivate`),
    [keys.customerDebt(customerId), keys.customers, ['customer-addresses', customerId]],
    undefined,
    { done: 'saved' },
  )
  const title = addressTitle(placeName(address), address.floor)

  return (
    <Row>
      <span className="block font-semibold">{title}</span>
      {addressDetails(address) && <span className="block text-[13px] text-tg-hint">{addressDetails(address)}</span>}
      {removable && !impersonating && (
        <Confirm
          label={t('removeAddressOf', { name: title })}
          compactLabel={t('removeAddress')}
          hint={t('removeAddressHint')}
          confirmLabel={t('removeAddressConfirm')}
          onConfirm={() => remove.mutate(undefined)}
          busy={remove.isPending}
        />
      )}
      <ErrorText error={remove.error} />
    </Row>
  )
}
