import { useState } from 'react'
import type { CustomerMenu, CustomerOrder } from '../../api/customerTypes.ts'
import { date, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { controlBox } from '../../ui/tokens.ts'
import { Button, Empty, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { emptyCart, maxQty } from '../cart.ts'
import { useBalance, useCustomerOrders } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { CustomerError } from '../ui.tsx'

/** Copies text; falls back to a selected hidden field where the Clipboard API is missing (older webviews). */
async function copyText(text: string): Promise<boolean> {
  try {
    if (navigator.clipboard) {
      await navigator.clipboard.writeText(text)
      return true
    }
  } catch {
    // Fall through to the legacy path.
  }

  try {
    const field = document.createElement('textarea')
    field.value = text
    field.setAttribute('readonly', '')
    field.style.position = 'fixed'
    field.style.opacity = '0'
    document.body.append(field)
    field.select()
    const copied = document.execCommand('copy')
    field.remove()
    return copied
  } catch {
    return false
  }
}

/** "Qarzim" and "Qarzni to'lash": the debt counts open credit orders too, as the credit limit does. */
function Balance() {
  const balance = useBalance(true)
  const [copied, setCopied] = useState<boolean | null>(null)
  if (balance.isPending) return <Loading />
  if (balance.error) return <CustomerError error={balance.error} onRetry={() => void balance.refetch()} />
  const { debt, card } = balance.data
  return (
    <section role="region" aria-labelledby="balance-title" className="mb-3 rounded-card bg-linear-135 from-tg-hero-from to-tg-hero-to p-4 text-tg-button-text">
      <h2 id="balance-title" className="text-sm font-semibold">
        {t('custBalanceTitle')}
      </h2>
      <p className="text-2xl leading-tight font-extrabold break-words">{debt > 0 ? t('custDebt', { sum: money(debt) }) : t('custNoDebt')}</p>
      {debt > 0 && card && (
        <div className="mt-3 grid gap-2">
          <p className="text-sm font-semibold break-words">
            {t('custPayToCard', { card: card.number })}
            {card.holder && <span> · {card.holder}</span>}
          </p>
          <button
            type="button"
            className={`${controlBox} bg-tg-button-text px-4 font-semibold text-tg-hero-to`}
            onClick={() => void copyText(card.number).then(setCopied)}
          >
            {t('custPayDebt')}
          </button>
          <Status text={copied === null ? null : copied ? t('custCopied') : t('custCopyFailed', { card: card.number })} />
        </div>
      )}
    </section>
  )
}

function OrderRow({ order, onRepeat, repeating }: { order: CustomerOrder; onRepeat: () => void; repeating: boolean }) {
  const navigation = useCustomerNavigation()
  return (
    <li className="py-1">
      <button type="button" className="flex min-h-11 w-full items-center gap-3 py-2 text-left" onClick={() => navigation.push({ name: 'order', id: order.id })}>
        <span className="min-w-0 flex-1 break-words">
          <b className="block">{date(order.menuDate)}</b>
          <span className="block text-[13px] leading-snug text-tg-hint">
            {order.items.map((item) => `${item.name} × ${item.qty}`).join(', ')} · {order.address.name} · {t(`order_${order.status}`)}
          </span>
        </span>
        <span className="shrink-0 font-semibold">{t('sum', { sum: money(order.total) })}</span>
      </button>
      {order.status !== 'cancelled' && (
        <Button variant="link" onClick={onRepeat} busy={repeating}>
          {t('custRepeat')}
        </Button>
      )}
    </li>
  )
}

/** "Tarix va balans" (SPEC "Mijoz Mini App'i" 5): past orders, the debt at this cook, and "Takrorlash". */
export function HistoryScreen() {
  const { api, carts, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const orders = useCustomerOrders(!preview)
  const [repeatNote, setRepeatNote] = useState<string | null>(null)
  const [repeating, setRepeating] = useState<number | null>(null)

  // "Takrorlash": the same dishes from today's menu, where they are still available.
  const repeat = async (order: CustomerOrder) => {
    setRepeating(order.id)
    setRepeatNote(null)
    try {
      const menu = await api.get<CustomerMenu>('/api/customer/menus/today')
      if (!menu.acceptingOrders) {
        setRepeatNote(t('acceptClosed'))
        return
      }

      const lines: Record<string, number> = {}
      let skipped = false
      for (const line of order.items) {
        const item = menu.items.find((candidate) => candidate.dishId === line.dishId)
        const qty = item ? Math.min(line.qty, maxQty(emptyCart, item)) : 0
        if (item && qty > 0) lines[String(item.id)] = qty
        if (qty < line.qty) skipped = true
      }

      if (Object.keys(lines).length === 0) {
        setRepeatNote(t('custRepeatNothing'))
        return
      }

      const current = carts.get(menu.id)
      carts.set(menu.id, { ...emptyCart, paymentMethod: current.paymentMethod, lines })
      navigation.tab('menu')
      navigation.replace({ name: 'menu', menuId: menu.id })
      if (skipped) setRepeatNote(t('custRepeatPartial'))
    } catch {
      setRepeatNote(t('noMenuToday'))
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
  return (
    <Screen title={t('custOrdersTitle')}>
      <Balance />
      <Status text={repeatNote} />
      <Section title={t('custHistoryTitle')} labelled>
        {orders.isPending && <Loading />}
        <CustomerError error={orders.error} onRetry={() => void orders.refetch()} />
        {orders.data && list.length === 0 && <Empty text={t('custNoOrders')} />}
        <ul className="divide-y divide-tg-line">
          {list.map((order) => (
            <OrderRow key={order.id} order={order} repeating={repeating === order.id} onRepeat={() => void repeat(order)} />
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
