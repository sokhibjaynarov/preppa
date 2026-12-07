import { useQueryClient } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerDebtDetail, DebtStatement, DebtStatementSent, PaymentRecorded } from '../../api/types.ts'
import { date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { addressDetails, addressTitle, placeName } from '../../ui/address.ts'
import { copyText } from '../../ui/copy.ts'
import { Hero, StatusPill } from '../../ui/display.tsx'
import { errorText, toNumber } from '../../ui/helpers.ts'
import { List, Row } from '../../ui/list.tsx'
import { Alert, Button, Confirm, ErrorText, Field, InlineRow, Loading, Screen, Section, Segmented, Status } from '../../ui/ui.tsx'
import { useImpersonation } from '../impersonation.ts'
import { keys, useCustomerDebt, useSave } from '../queries.ts'
import { useApi } from '../routes.ts'

const som = (value: number) => t('sum', { sum: money(value) })

/** Digits only, at most 10 (the server caps a payment at 1 000 000 000). */
const digitsOf = (value: string) => value.replace(/\D/g, '').slice(0, 10)

const spaced = (digits: string) => (digits === '' ? '' : money(Number(digits)))

function Line({ label, value, sub }: { label: ReactNode; value: ReactNode; sub?: ReactNode }) {
  return (
    <li className="flex min-h-11 items-center gap-3 px-4 py-3">
      <span className="min-w-0 flex-1 break-words">
        <span className="block">{label}</span>
        {sub && <span className="mt-0.5 block text-[13px] leading-snug text-tg-hint">{sub}</span>}
      </span>
      <span className="shrink-0 font-semibold tabular-nums">{value}</span>
    </li>
  )
}

/** Payment by total amount: the server spreads it over the oldest orders; the request id is kept until it succeeds. */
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
      })
    },
    [keys.customerDebt(detail.id), keys.customerDebts, keys.statement(detail.id)],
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
    { done: 'paymentSaved' },
  )
  const submit = () => {
    if (value <= 0) return
    setResult(null)
    pay.mutate(undefined)
  }
  const label = value > 0 ? t('paymentSubmit', { amount: money(value) }) : t('paymentSubmitEmpty')
  const native = useMainButton(payable > 0 ? { text: label, onClick: submit, enabled: value > 0, loading: pay.isPending } : null)

  if (payable <= 0) return result ? <Status text={result} /> : null

  const failure = pay.error
  const max = failure instanceof ApiError && failure.code === 'payment_exceeds_debt' && typeof failure.body.maxAmount === 'number' ? failure.body.maxAmount : null

  return (
    <Section title={t('paymentTitle')}>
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
        {failure && <Alert text={max !== null ? `${errorText(failure)}. ${t('paymentMax', { amount: money(max) })}` : errorText(failure)} />}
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

/** The credit limit (plan decision 15): empty means no limit. */
function CreditLimit({ detail }: { detail: CustomerDebtDetail }) {
  const api = useApi()
  const client = useQueryClient()
  const [limit, setLimit] = useState(detail.creditLimit === null ? '' : String(detail.creditLimit))
  const [saved, setSaved] = useState(false)
  const save = useSave(
    () => api.patch<CustomerDebtDetail>(`/api/cook/customers/${detail.id}`, { creditLimit: toNumber(limit) }),
    [keys.customerDebts],
    (updated) => {
      client.setQueryData(keys.customerDebt(detail.id), updated)
      setSaved(true)
    },
    { done: 'saved' },
  )
  return (
    <Section>
      <InlineRow
        action={
          <Button onClick={() => save.mutate(undefined)} busy={save.isPending}>
            {t('save')}
          </Button>
        }
      >
        <Field
          flush
          label={t('creditLimitLabel')}
          inputMode="numeric"
          autoComplete="off"
          placeholder={t('creditLimitHint')}
          value={spaced(limit)}
          onChange={(event) => {
            setSaved(false)
            setLimit(digitsOf(event.target.value))
          }}
        />
      </InlineRow>
      <ErrorText error={save.error} />
      {saved && <p className="mt-2 text-sm text-tg-hint">{t('creditLimitSaved')}</p>}
    </Section>
  )
}

/** "Hisob-kitob": sent through the bot after a confirmation (once per request id), or copied for any other channel. */
function Statement({ detail }: { detail: CustomerDebtDetail }) {
  const api = useApi()
  const client = useQueryClient()
  // An admin acting as the cook does not write to the customer in the cook's name (403 impersonation_not_allowed): copy only.
  const impersonating = useImpersonation() !== null
  const [status, setStatus] = useState<string | null>(null)
  const requestId = useRef<string | null>(null)
  const send = useSave(
    () => {
      requestId.current ??= globalThis.crypto.randomUUID()
      return api.post<DebtStatementSent>(`/api/cook/customers/${detail.id}/statement`, { clientRequestId: requestId.current })
    },
    [],
    () => {
      requestId.current = null
      setStatus(t('statementSent'))
    },
  )
  const copy = async () => {
    try {
      const statement = await client.fetchQuery({
        queryKey: keys.statement(detail.id),
        queryFn: ({ signal }) => api.get<DebtStatement>(`/api/cook/customers/${detail.id}/statement`, signal),
      })
      setStatus(t((await copyText(statement.text)) ? 'statementCopied' : 'statementCopyFailed'))
    } catch (error) {
      setStatus(errorText(error))
    }
  }

  return (
    <Section title={t('statementTitle')}>
      {impersonating ? null : detail.canMessage ? (
        <Confirm tone="neutral" label={t('statementSend')} confirmLabel={t('statementConfirm')} hint={t('statementHint')} onConfirm={() => send.mutate(undefined)} busy={send.isPending} />
      ) : (
        <>
          <Button block disabled>
            {t('statementSend')}
          </Button>
          <p className="my-2 text-sm text-tg-hint">{t('statementCannot')}</p>
        </>
      )}
      {!impersonating && <div className="h-2" />}
      <Button block variant="soft" onClick={() => void copy()}>
        {t('statementCopy')}
      </Button>
      <ErrorText error={send.error} />
      {status && <p className="mt-2 text-sm text-tg-hint" role="status">{status}</p>}
    </Section>
  )
}

const methodKey = (method: string): MessageKey | null => (method === 'cash' ? 'pay_cash' : method === 'card' ? 'pay_card' : null)

/**
 * The customer card (SPEC "Oshpaz paneli" 8, step 10): debt, unpaid orders, payment, limit, statement, addresses, payments.
 * A badge says the customer turned the weekly reminder off (step 15), so the cook knows why none went.
 */
export function CustomerDebtScreen({ id }: { id: number }) {
  const card = useCustomerDebt(id)
  const detail = card.data

  return (
    <Screen title={detail?.firstName ?? t('customersTitle')}>
      {card.isPending && <Loading />}
      <ErrorText error={card.error} onRetry={() => void card.refetch()} />
      {detail && (
        <>
          <Hero
            badge={detail.debtRemindersEnabled ? undefined : <StatusPill tone="inverse">{t('customerDebtRemindersOff')}</StatusPill>}
            label={t('customerDebtTotal')}
            value={detail.debt > 0 ? som(detail.debt) : t('customerNoDebt')}
            aside={detail.phone ?? undefined}
          />
          {(detail.ledgerBalance < 0 || detail.openCreditOrders > 0) && (
            <List>
              {detail.ledgerBalance < 0 && <Line label={t('customerDebtClosed')} value={som(-detail.ledgerBalance)} />}
              {detail.openCreditOrders > 0 && <Line label={t('customerDebtOpen')} value={som(detail.openCreditOrders)} />}
            </List>
          )}
          <PaymentForm key={`pay-${detail.id}`} detail={detail} />
          {(detail.unpaidOrders.length > 0 || detail.openOrders.length > 0) && (
            <>
              <h2 className="mt-4 mb-2 text-lg font-bold">{t('customerUnpaidTitle')}</h2>
              <List label={t('customerUnpaidTitle')}>
                {detail.unpaidOrders.map((order) => (
                  <Line
                    key={order.orderId}
                    label={date(order.menuDate)}
                    sub={order.paid > 0 ? t('customerUnpaidPart', { total: money(order.total), paid: money(order.paid) }) : undefined}
                    value={som(order.remaining)}
                  />
                ))}
                {detail.openOrders.map((order) => (
                  <Line key={order.orderId} label={date(order.menuDate)} sub={t('customerOpenOrder')} value={som(order.total)} />
                ))}
              </List>
            </>
          )}
          <CreditLimit key={`limit-${detail.id}`} detail={detail} />
          <Statement detail={detail} />
          {detail.addresses.length > 0 && (
            <>
              <h2 className="mt-4 mb-2 text-lg font-bold">{t('customerAddresses')}</h2>
              <List label={t('customerAddresses')}>
                {detail.addresses.map((address) => (
                  <Row key={address.id}>
                    <span className="block font-semibold">{addressTitle(placeName(address), address.floor)}</span>
                    {addressDetails(address) && <span className="block text-[13px] text-tg-hint">{addressDetails(address)}</span>}
                  </Row>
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
                    sub={[`${date(payment.createdAt.slice(0, 10))} ${time(payment.createdAt)}`, payment.note].filter(Boolean).join(' · ')}
                    value={som(payment.amount)}
                  />
                )
              })}
            </List>
          )}
        </>
      )}
    </Screen>
  )
}
