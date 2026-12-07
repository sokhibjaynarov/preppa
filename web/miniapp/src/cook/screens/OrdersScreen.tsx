import type { Order } from '../../api/types.ts'
import { money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { placeName } from '../../ui/address.ts'
import { StatusPill } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { List, Row } from '../../ui/list.tsx'
import { Button, Empty, ErrorText, Loading, Screen } from '../../ui/ui.tsx'
import { keys, useMenu, useMenuOrders, useSave, useToday } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'
import { receiptTone, statusTone } from './orderTones.ts'


/** "To'landi" after the close (step 7): cash or card transfer; a second tap creates no second payment. */
function MarkPaid({ order }: { order: Order }) {
  const api = useApi()
  const pay = useSave(
    (method: 'cash' | 'card') => api.post<Order>(`/api/cook/orders/${order.id}/payment`, { method }),
    [keys.orders(order.menuId), keys.summary(order.menuId)],
    undefined,
    { done: 'paymentSaved' },
  )
  if (order.status === 'cancelled') return null
  if (order.paidStatus === 'paid') {
    return (
      <div className="px-4 pb-3">
        <StatusPill tone="success">{t('paid')}</StatusPill>
      </div>
    )
  }
  return (
    <div className="px-4 pb-3">
      <div className="grid grid-cols-2 gap-2">
        <Button onClick={() => pay.mutate('cash')} busy={pay.isPending}>
          {t('paidCash')}
        </Button>
        <Button onClick={() => pay.mutate('card')} busy={pay.isPending}>
          {t('paidCard')}
        </Button>
      </div>
      <ErrorText error={pay.error} />
    </div>
  )
}

/**
 * Buyurtmalar (SPEC "Oshpaz paneli" 5): today's live orders, refreshed every 10 seconds; kitchen count per dish,
 * orders per address, and phone orders added on a customer's behalf. After the close (step 7): a late phone order,
 * "To'landi" per order, and the deadline summary.
 */
export function OrdersScreen({ menuId }: { menuId?: number }) {
  const navigation = useNavigation()
  const today = useToday(menuId === undefined)
  const shownMenuId = menuId ?? today.data?.menu?.id
  const orders = useMenuOrders(shownMenuId)
  const menu = useMenu(shownMenuId)
  const closed = menu.data?.status === 'closed' || menu.data?.status === 'delivered'

  return (
    <Screen
      title={t('ordersTitle')}
      actions={
        shownMenuId !== undefined ? (
          <>
            <Button onClick={() => navigation.push({ name: 'order-new', menuId: shownMenuId })}>
              <Icon name="plus" size={18} />
              {closed ? t('addLateOrder') : t('addOrder')}
            </Button>
            <Button onClick={() => navigation.push({ name: 'summary', menuId: shownMenuId })}>{t('summaryTitle')}</Button>
          </>
        ) : undefined
      }
    >
      {menuId === undefined && today.isPending && <Loading />}
      <ErrorText error={today.error ?? orders.error} onRetry={() => void (today.error ? today.refetch() : orders.refetch())} />
      {menuId === undefined && today.data && !today.data.menu && <Empty text={t('noOpenMenu')} />}
      {orders.data && (
        <>
          <div className="mb-5 grid grid-cols-2 gap-2">
            <div className="rounded-control bg-tg-section px-3 py-2">
              <b className="block text-xl tabular-nums">{orders.data.orders.filter((order) => order.status !== 'cancelled').length}</b>
              <span className="text-sm text-tg-hint">{t('statOrders')}</span>
            </div>
            <div className="rounded-control bg-tg-section px-3 py-2">
              <b className="block text-xl tabular-nums">{money(orders.data.orders.filter((order) => order.status !== 'cancelled').reduce((sum, order) => sum + order.total, 0))}</b>
              <span className="text-sm text-tg-hint">{t('statTotal')}</span>
            </div>
          </div>
          <h2 className="mb-2 text-lg font-extrabold">{t('byDish')}</h2>
          {orders.data.dishes.length === 0 ? (
            <Empty text={t('noOrders')} />
          ) : (
            <List>
              {orders.data.dishes.map((dish) => (
                <Row key={dish.menuItemId}>
                  <span className="font-semibold">{t('dishQty', { name: dish.name, qty: String(dish.qty) })}</span>
                </Row>
              ))}
            </List>
          )}
          {orders.data.addresses.length > 0 && (
            <>
              <h2 className="mt-5 mb-2 text-lg font-extrabold">{t('byAddress')}</h2>
              <List>
                {orders.data.addresses.map((address) => (
                  <Row key={address.addressId}>
                    {t('addressTotal', {
                      // A hidden personal address (step 14) comes as the customer's name only: "Aziza (Shaxsiy manzil)".
                      address: address.hidden ? `${address.name} (${t('personalAddressHidden')})` : address.name,
                      orders: String(address.orders),
                      sum: money(address.total),
                    })}
                  </Row>
                ))}
              </List>
            </>
          )}
          {orders.data.orders.length > 0 && (
            <section aria-labelledby="orders-list-title">
              <h2 id="orders-list-title" className="mt-5 mb-2 text-lg font-extrabold">
                {t('ordersTitle')}
              </h2>
              <ul className="mb-3 divide-y divide-tg-line overflow-hidden rounded-card bg-tg-section">
                {orders.data.orders.map((order) => (
                  <li key={order.id}>
                    <button
                      type="button"
                      className="flex min-h-11 w-full items-start gap-3 px-4 py-3 text-left"
                      onClick={() => navigation.push({ name: 'order-edit', menuId: order.menuId, orderId: order.id })}
                    >
                      <span className="min-w-0 flex-1 break-words">
                        <b className={order.status === 'cancelled' ? 'block text-tg-hint line-through' : 'block'}>{order.customerName}</b>
                        <span className="block text-[13px] leading-snug text-tg-hint">
                          {placeName({ name: order.addressName, hidden: order.address?.hidden })} · {order.items.map((item) => `${item.name} × ${item.qty}`).join(', ')} · {time(order.createdAt)}
                        </span>
                        {order.comment && <span className="mt-0.5 block text-[13px]">{order.comment}</span>}
                        {order.status !== 'cancelled' && (
                          <span className="mt-1.5 flex flex-wrap gap-1.5">
                            <StatusPill tone={statusTone[order.status]}>{t(`order_${order.status}`)}</StatusPill>
                            {/* After the close a paid order already says "To'langan" below. */}
                            {order.receipt && !(closed && order.receipt === 'confirmed') && <StatusPill tone={receiptTone[order.receipt]}>{t(`receiptStatus_${order.receipt}`)}</StatusPill>}
                          </span>
                        )}
                      </span>
                      <span className="shrink-0 font-bold">
                        {order.status === 'cancelled' ? <StatusPill tone="danger">{t('order_cancelled')}</StatusPill> : t('sum', { sum: money(order.total) })}
                      </span>
                    </button>
                    {order.receipt && order.status !== 'cancelled' && (
                      <div className="px-4 pb-3">
                        <Button
                          variant={order.receipt === 'pending' ? 'primary' : 'secondary'}
                          onClick={() => navigation.push({ name: 'order-receipt', menuId: order.menuId, orderId: order.id })}
                        >
                          {t('receiptView')}
                        </Button>
                      </div>
                    )}
                    {closed && <MarkPaid order={order} />}
                  </li>
                ))}
              </ul>
            </section>
          )}
        </>
      )}
    </Screen>
  )
}
