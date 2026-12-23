import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type { CustomerMenu, CustomerMenuDays, CustomerOrder } from '../../api/customerTypes.ts'
import { date, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { formatCard } from '../../ui/card.ts'
import { copyText } from '../../ui/copy.ts'
import { isGone } from '../../ui/helpers.ts'
import { controlBox } from '../../ui/tokens.ts'
import { Button, Empty, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { emptyCart, maxQty } from '../cart.ts'
import { customerKeys, useBalance, useCustomerOrders } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { CustomerError, LoadError } from '../ui.tsx'

/**
 * "To'lanmagan" and "To'lash": what is still to pay; cash a courier already took counts as paid (owner, 2026-12-08).
 * With nothing to pay it says so only when there are orders and all of them are paid (`allPaid`, null while they load):
 * a new order is not in the unpaid sum before its menu closes, and it is not paid either.
 */
function Balance({ allPaid }: { allPaid: boolean | null }) {
  const balance = useBalance(true)
  const [copied, setCopied] = useState<boolean | null>(null)
  if (balance.isPending || (balance.data?.debt === 0 && allPaid === null)) return <Loading />
  if (!balance.data) return <LoadError query={balance} />
  const { debt, card } = balance.data
  if (debt === 0 && !allPaid) return null
  const large = 'text-2xl leading-tight font-extrabold'
  return (
    <section role="region" aria-labelledby="balance-title" className="mb-3 rounded-card bg-linear-135 from-tg-hero-from to-tg-hero-to p-4 text-tg-button-text">
      <h2 id="balance-title" className={debt > 0 ? 'text-sm font-semibold' : large}>
        {t(debt > 0 ? 'custBalanceTitle' : 'custNoDebt')}
      </h2>
      {debt > 0 && <p className={large}>{t('sum', { sum: money(debt) })}</p>}
      {debt > 0 && card && (
        <div className="mt-3 grid gap-2">
          <p className="text-sm font-semibold">
            <span className="whitespace-nowrap tabular-nums">{t('custPayToCard', { card: formatCard(card.number) })}</span>
            {card.holder && <span> · {card.holder}</span>}
          </p>
          <button
            type="button"
            className={`${controlBox} bg-tg-button-text px-4 font-semibold text-tg-hero-to focus-visible:outline-tg-button-text!`}
            onClick={() => void copyText(card.number).then(setCopied)}
          >
            {t('custPayDebt')}
          </button>
          <Status inverse text={copied === null ? null : copied ? t('custCopied') : t('custCopyFailed', { card: formatCard(card.number) })} />
        </div>
      )}
    </section>
  )
}

/** What "Takrorlash" came to when it opened no menu: an answer, or a failed call. Shown under that order. */
type Outcome = { orderId: number } & ({ note: string } | { error: unknown })

function OrderRow({ order, onRepeat, repeating, outcome }: { order: CustomerOrder; onRepeat: () => void; repeating: boolean; outcome: Outcome | null }) {
  const navigation = useCustomerNavigation()
  return (
    <li className="py-1">
      <button type="button" className="flex min-h-11 w-full items-center gap-3 py-2 text-left" onClick={() => navigation.push({ name: 'order', id: order.id })}>
        <span className="min-w-0 flex-1">
          <b className="block">{date(order.menuDate)}</b>
          <span className="block text-[13px] leading-snug text-tg-hint">
            {order.items.map((item) => `${item.name} × ${item.qty}`).join(', ')} · {order.address.name} · <span className="text-tg-text">{t(`order_${order.status}`)}</span>
          </span>
        </span>
        <span className="shrink-0 font-semibold">{t('sum', { sum: money(order.total) })}</span>
      </button>
      {order.status !== 'cancelled' && (
        <Button variant="link" onClick={onRepeat} busy={repeating}>
          {t('custRepeat')}
        </Button>
      )}
      <Status text={outcome && 'note' in outcome ? outcome.note : null} />
      {outcome && 'error' in outcome && <CustomerError error={outcome.error} onRetry={onRepeat} />}
    </li>
  )
}

/** "Tarix va balans" (SPEC "Mijoz Mini App'i" 5): past orders, what is unpaid at this cook, and "Takrorlash". */
export function HistoryScreen() {
  const { api, carts, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const orders = useCustomerOrders(!preview)
  const [outcome, setOutcome] = useState<Outcome | null>(null)
  const [repeating, setRepeating] = useState<number | null>(null)

  const client = useQueryClient()

  // "Takrorlash": the same dishes, where they are still available, from the first day still taking orders (today, else
  // tomorrow's...) without an order of the customer's yet. With an order on every one of them the first is opened to be
  // changed (one order per menu), and the menu screen says so.
  const repeat = async (order: CustomerOrder) => {
    const say = (note: string) => setOutcome({ orderId: order.id, note })
    setRepeating(order.id)
    setOutcome(null)
    try {
      const days = await client.fetchQuery({
        queryKey: customerKeys.menuDays,
        queryFn: ({ signal }) => api.get<CustomerMenuDays>('/api/customer/menus/available', signal),
        staleTime: 0,
      })
      const open = days.menus.filter((day) => day.acceptingOrders)
      const target = open.find((day) => day.myOrderId === null) ?? open[0]
      if (!target) {
        say(days.menus.length > 0 ? t('acceptClosed') : t('noMenuToday'))
        return
      }

      if (target.myOrderId !== null) {
        navigation.tab('menu')
        navigation.replace({ name: 'menu', menuId: target.id, editOrderId: target.myOrderId, notice: 'already_ordered' })
        return
      }

      const menu = await api.get<CustomerMenu>(`/api/customer/menus/${target.id}`)
      if (!menu.acceptingOrders) {
        say(t('acceptClosed'))
        return
      }

      const lines: Record<string, number> = {}
      const skipped: string[] = []
      for (const line of order.items) {
        // A set by its set id, a dish by its dish id among dishes on sale alone (a set row has no dish id).
        const item = menu.items.find((candidate) =>
          line.kind === 'set' ? candidate.kind === 'set' && candidate.setId === line.setId : candidate.kind !== 'set' && candidate.dishId === line.dishId,
        )
        const qty = item ? Math.min(line.qty, maxQty(emptyCart, item)) : 0
        if (item && qty > 0) lines[String(item.id)] = qty
        if (qty < line.qty) skipped.push(t('dishQty', { name: line.name, qty: String(line.qty - qty) }))
      }

      if (Object.keys(lines).length === 0) {
        say(t('custRepeatNothing'))
        return
      }

      const current = carts.get(menu.id)
      // The way the last order came (step 19): pickup again if it was picked up, else delivery.
      carts.set(menu.id, { ...emptyCart, paymentMethod: current.paymentMethod, lines, pickup: order.fulfillment === 'pickup' ? true : null })
      navigation.tab('menu')
      // The menu screen says what is missing: this one is gone by then.
      navigation.replace({ name: 'menu', menuId: menu.id, notRepeated: skipped.length > 0 ? skipped.join(', ') : undefined })
    } catch (error) {
      if (isGone(error)) say(t('noMenuToday'))
      else setOutcome({ orderId: order.id, error })
    } finally {
      setRepeating(null)
    }
  }

  if (preview) {
    return (
      <Screen title={t('custOrdersTitle')}>
        <Empty text={t('custPreviewNoOrders')} />
      </Screen>
    )
  }

  const list = orders.data?.pages.flatMap((page) => page.orders) ?? []
  const live = list.filter((order) => order.status !== 'cancelled')
  const allPaid = live.length > 0 && live.every((order) => order.paidStatus === 'paid')
  return (
    <Screen title={t('custOrdersTitle')}>
      <Balance allPaid={orders.isPending ? null : allPaid} />
      <Section title={t('custHistoryTitle')} labelled>
        {orders.isPending && <Loading />}
        <LoadError query={orders} />
        {orders.data && list.length === 0 && <Empty text={t('custNoOrders')} />}
        <ul className="divide-y divide-tg-line">
          {list.map((order) => (
            <OrderRow
              key={order.id}
              order={order}
              repeating={repeating === order.id}
              onRepeat={() => void repeat(order)}
              outcome={outcome?.orderId === order.id ? outcome : null}
            />
          ))}
        </ul>
        {orders.hasNextPage && (
          <Button onClick={() => void orders.fetchNextPage()} busy={orders.isFetchingNextPage}>
            {t('custMoreOrders')}
          </Button>
        )}
      </Section>
    </Screen>
  )
}
