import { useState } from 'react'
import { ApiError, refusedWith } from '../../api/client.ts'
import type * as Api from '../../api/contract.generated.ts'
import { money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { openExternalLink, shareTelegramLink } from '../../telegram/sdk.ts'
import { copyText } from '../../ui/copy.ts'
import { StatusPill } from '../../ui/display.tsx'
import type { PillTone } from '../../ui/display.tsx'
import { errorText } from '../../ui/helpers.ts'
import { rowGap } from '../../ui/tokens.ts'
import { Alert, Button, Check, Confirm, Empty, ErrorText, Field, LoadError, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { lastError, useSave } from '../../api/useSave.ts'
import { amountChangedText } from '../amountChanged.ts'
import { useImpersonation } from '../impersonation.ts'
import { keys, useSettings } from '../queries.ts'
import { useApi } from '../routes.ts'
import type { CookCourierAddress, CookCourierLink, CookCourierLinks, CookCourierPayment, CourierConfirmAll, CourierLinkState } from '../courierTypes.ts'
import { useQuery } from '@tanstack/react-query'

const courierKey = (menuId: number) => ['courier-links', menuId] as const

/** What the cash of a menu's couriers changes: also what its customers have not paid, on their cards and in their list. */
const cashKeys = (menuId: number) => [courierKey(menuId), keys.summary(menuId), keys.orders(menuId), ['customer-debt'], keys.customerDebts]

/** A stop by name; a personal one hidden from an admin acting as the cook (step 14) is "Aziz (Shaxsiy manzil)". */
const stopTitle = (address: CookCourierAddress) => (address.hidden ? `${address.title} (${t('personalAddressHidden')})` : address.title)

const states: Record<CourierLinkState, { key: MessageKey; tone: PillTone }> = {
  active: { key: 'courierStateActive', tone: 'success' },
  expired: { key: 'courierStateExpired', tone: 'neutral' },
  revoked: { key: 'courierStateRevoked', tone: 'danger' },
}

/**
 * The cook's courier links for a closed menu (step 13): pick the stops, make a link, send it; then the reconciliation
 * per link and the cash the courier entered, to confirm or reject. An admin acting as the cook (step 14) never hands out
 * a courier link: no new link, share, copy or revoke (the server refuses them, 403 impersonation_not_allowed); the
 * reconciliation and the cash stay.
 */
export function CourierScreen({ menuId }: { menuId: number }) {
  const api = useApi()
  const impersonating = useImpersonation() !== null
  const links = useQuery({
    queryKey: courierKey(menuId),
    queryFn: ({ signal }) => api.get<CookCourierLinks>(`/api/cook/menus/${menuId}/courier-links`, signal),
  })
  const data = links.data

  return (
    <Screen title={t('courierScreenTitle')}>
      {links.isPending && <Loading />}
      <LoadError query={links} />
      {data && data.addresses.length === 0 && <Empty text={t('courierNoAddresses')} />}
      {data && data.addresses.length > 0 && (
        <>
          <Unassigned addresses={data.addresses} />
          {!impersonating && <NewLink menuId={menuId} addresses={data.addresses} />}
          {data.links.map((link) => (
            <LinkCard key={link.id} menuId={menuId} link={link} addresses={data.addresses} handsOut={!impersonating} />
          ))}
        </>
      )}
    </Screen>
  )
}

function Unassigned({ addresses }: { addresses: CookCourierAddress[] }) {
  const free = addresses.filter((address) => address.linkId === null)
  if (free.length === 0 || free.length === addresses.length) return null
  return (
    <p role="note" className="mb-3 rounded-control bg-warning/10 px-4 py-3 text-warning">
      {t('courierUnassigned', { addresses: free.map(stopTitle).join(', ') })}
    </p>
  )
}

function NewLink({ menuId, addresses }: { menuId: number; addresses: CookCourierAddress[] }) {
  const api = useApi()
  const settings = useSettings()
  const free = addresses.filter((address) => address.linkId === null)
  const [chosen, setChosen] = useState<number[]>([])
  const [name, setName] = useState('')
  const isFree = (id: number) => free.some((address) => address.id === id)
  const picked = chosen.filter(isFree)
  // Every ticked stop is on a link by now (made by a try whose answer was lost, or on another phone).
  const taken = chosen.length > 0 && picked.length === 0

  const create = useSave(
    (input: { courierName: string | null; addressIds: number[]; open: boolean }) =>
      api.post<CookCourierLink>(`/api/cook/menus/${menuId}/courier-links`, { courierName: input.courierName, addressIds: input.addressIds } satisfies Api.CreateCourierLinkRequest),
    [courierKey(menuId)],
    (link, input) => {
      setChosen([])
      setName('')
      if (input.open && link.url) openExternalLink(link.url)
    },
    { done: 'courierLinkCreated', staleOn: ['address_already_assigned'], isDone: ({ addressIds }) => !addressIds.some(isFree) },
  )

  const toggle = (id: number, on: boolean) => setChosen((current) => (on ? [...current.filter(isFree), id] : current.filter((other) => other !== id && isFree(other))))
  const all = free.length > 0 && picked.length === free.length

  return (
    <Section title={t('courierNewLink')} labelled>
      <div className="grid">
        {free.length > 1 && <Check label={t('courierAll')} checked={all} onChange={(on) => setChosen(on ? free.map((address) => address.id) : [])} />}
        {addresses.map((address) => (
          <Check
            key={address.id}
            label={`${t('courierStopOption', { address: stopTitle(address), orders: String(address.orders), sum: money(address.cash) })}${address.linkId !== null ? ` · ${t('courierOnLink')}` : ''}`}
            checked={address.linkId === null && picked.includes(address.id)}
            disabled={address.linkId !== null}
            onChange={(on) => toggle(address.id, on)}
          />
        ))}
      </div>
      <Field label={t('courierNameField')} value={name} maxLength={60} onChange={(event) => setName(event.target.value)} />
      <div className={`grid ${rowGap}`}>
        <Button
          variant="primary"
          block
          disabled={picked.length === 0}
          busy={create.isPending}
          onClick={() => create.mutate({ courierName: name.trim() || null, addressIds: picked, open: false })}
        >
          {t('courierCreate')}
        </Button>
        {/* The cook delivers herself: every free stop (or the chosen ones), in her name, opened at once (decision 16). Not
            the other stops when the chosen ones have just gone: those were left for somebody else. */}
        <Button
          block
          disabled={free.length === 0 || taken}
          busy={create.isPending}
          onClick={() =>
            create.mutate({
              courierName: settings.data?.displayName.trim() || null,
              addressIds: picked.length > 0 ? picked : free.map((address) => address.id),
              open: true,
            })
          }
        >
          {t('courierSelf')}
        </Button>
      </div>
      <ErrorText error={create.error} />
    </Section>
  )
}

/**
 * Why "Hammasini tasdiqlash" confirmed none of the payments: whose it was (`seen`: as the cook sent them, one of them may
 * be off the list by now) and what is wrong with it.
 */
function noneConfirmed(error: ApiError, seen: readonly CookCourierPayment[]): string | null {
  const payment = seen.find((row) => row.id === error.body.paymentId)
  if (!payment) return null
  const reason = amountChangedText(error, payment.amount) ?? (error.code === 'amount_changed' ? t('courierPaymentGone') : errorText(error))
  return t('courierNoneConfirmed', { name: payment.customerName, reason })
}

/** `handsOut`: share, copy and revoke the link (the cook's own panel, never an admin acting as the cook). */
function LinkCard({ menuId, link, addresses, handsOut }: { menuId: number; link: CookCourierLink; addresses: CookCourierAddress[]; handsOut: boolean }) {
  const api = useApi()
  const [status, setStatus] = useState<string | null>(null)
  const [gone, setGone] = useState<string | null>(null)
  const invalidate = cashKeys(menuId)
  const pending = link.payments.filter((payment) => payment.status === 'pending')
  const revoke = useSave(() => api.post<CookCourierLink>(`/api/cook/courier-links/${link.id}/revoke`), invalidate, undefined, { isDone: () => link.state !== 'active' })
  // Exactly what the cook sees, all or none: cash the courier enters meanwhile waits for its own confirm.
  const confirmAll = useSave(
    (seen: CookCourierPayment[]) =>
      api.post<CourierConfirmAll>(`/api/cook/courier-links/${link.id}/payments/confirm-all`, { payments: seen.map(({ id, amount }) => ({ id, amount })) } satisfies Api.ConfirmCourierPaymentsRequest),
    invalidate,
    undefined,
    { staleOn: ['amount_changed', 'courier_payment_exceeds_debt'], isDone: (seen) => !seen.some(({ id }) => pending.some((payment) => payment.id === id)) },
  )
  const stopped = confirmAll.error instanceof ApiError ? noneConfirmed(confirmAll.error, confirmAll.variables ?? []) : null
  const state = states[link.state]
  const stops = link.addressIds
    .map((id) => addresses.find((address) => address.id === id))
    .filter((address) => address !== undefined)
    .map(stopTitle)

  const share = async () => {
    if (!link.url) return
    if (shareTelegramLink(link.url)) return
    setStatus(t((await copyText(link.url)) ? 'courierCopied' : 'courierCopyFailed'))
  }
  const copy = async () => {
    if (link.url) setStatus(t((await copyText(link.url)) ? 'courierCopied' : 'courierCopyFailed'))
  }

  return (
    <Section title={link.courierName ?? t('courierLinkTitle', { id: String(link.id) })} labelled>
      <div className="mb-2 flex flex-wrap items-center gap-2">
        <StatusPill tone={state.tone}>{t(state.key)}</StatusPill>
        <span className="text-sm">{link.startedAt ? t('courierStartedAt', { time: time(link.startedAt) }) : t('courierNotStarted')}</span>
      </div>
      {stops.length > 0 && <p className="mb-2 text-sm">{stops.join(', ')}</p>}
      {link.state === 'active' && <p className="mb-2 text-sm">{t('courierExpiresAt', { time: time(link.expiresAt) })}</p>}

      <dl className="mb-3 grid gap-1">
        <Amount strong text={t('courierExpected', { sum: money(link.expected) })} />
        <Amount strong text={t('courierMarkedTotal', { sum: money(link.marked) })} />
        <Amount strong tone={link.difference !== 0 ? 'text-warning' : undefined} text={t('courierDifference', { sum: money(link.difference) })} />
        <Amount text={t('courierConfirmed', { sum: money(link.confirmed) })} />
        <Amount text={t('courierPending', { sum: money(link.pending) })} />
        {link.cookMarked > 0 && <Amount text={t('courierCookMarked', { sum: money(link.cookMarked) })} />}
      </dl>

      {pending.length > 0 && (
        <ul className="mb-3 grid gap-3">
          {pending.map((payment) => (
            <PendingPayment key={payment.id} menuId={menuId} payment={payment} onGone={() => setGone(payment.customerName)} />
          ))}
        </ul>
      )}
      {pending.length > 1 && (
        <div className="mb-3">
          <Button variant="primary" block busy={confirmAll.isPending} onClick={() => confirmAll.mutate(pending)}>
            {t('courierConfirmAll')}
          </Button>
        </div>
      )}
      {/* Outside the list and the button: both may be gone with the payment the words are about. */}
      {stopped ? <Alert text={stopped} /> : <ErrorText error={confirmAll.error} />}
      {gone !== null && <Alert text={`${gone}. ${t('courierPaymentGone')}`} />}

      {handsOut && link.state === 'active' && link.url && (
        <div className={`mb-3 grid grid-cols-2 ${rowGap}`}>
          <Button variant="primary" onClick={() => void share()}>
            {t('courierShare')}
          </Button>
          <Button onClick={() => void copy()}>{t('courierCopy')}</Button>
        </div>
      )}
      <Status text={status} />
      {handsOut && link.state === 'active' && (
        <Confirm label={t('courierRevoke')} confirmLabel={t('courierRevokeConfirm')} hint={t('courierRevokeHint')} busy={revoke.isPending} onConfirm={() => revoke.mutate(undefined)} />
      )}
      <ErrorText error={revoke.error} />
    </Section>
  )
}

function Amount({ text, strong, tone }: { text: string; strong?: boolean; tone?: string }) {
  return <dd className={`${strong ? 'font-semibold' : 'text-sm'} ${tone ?? ''}`}>{text}</dd>
}

/** `onGone`: the payment was rejected elsewhere or dropped with its order; the refreshed list no longer has this row. */
function PendingPayment({ menuId, payment, onGone }: { menuId: number; payment: CookCourierPayment; onGone: () => void }) {
  const api = useApi()
  const invalidate = cashKeys(menuId)
  const stale = {
    staleOn: ['amount_changed', 'not_found'],
    failed: (error: Error) => {
      if (refusedWith(error, 'not_found')) onGone()
    },
  }
  const confirm = useSave((amount: number) => api.post<CookCourierLinks>(`/api/cook/courier-payments/${payment.id}/confirm`, { amount } satisfies Api.ConfirmCourierPaymentRequest), invalidate, undefined, stale)
  const reject = useSave(() => api.post<CookCourierLinks>(`/api/cook/courier-payments/${payment.id}/reject`), invalidate, undefined, stale)
  const error = lastError(confirm, reject)
  const amountChanged = amountChangedText(error, confirm.variables ?? 0)

  return (
    <li className="grid gap-2 rounded-control bg-tg-bg p-3">
      <span className="font-semibold">{t('courierPayment', { name: payment.customerName, sum: money(payment.amount) })}</span>
      <div className={`grid grid-cols-2 items-start ${rowGap}`}>
        <Button variant="primary" label={t('courierPaymentConfirmFor', { name: payment.customerName })} busy={confirm.isPending} onClick={() => confirm.mutate(payment.amount)}>
          {t('courierPaymentConfirm')}
        </Button>
        <Confirm
          label={t('courierPaymentRejectFor', { name: payment.customerName })}
          compactLabel={t('courierPaymentReject')}
          confirmLabel={t('courierPaymentRejectConfirm')}
          busy={reject.isPending}
          onConfirm={() => reject.mutate(undefined)}
        />
      </div>
      {amountChanged ? <Alert text={amountChanged} /> : <ErrorText error={error} />}
    </li>
  )
}
