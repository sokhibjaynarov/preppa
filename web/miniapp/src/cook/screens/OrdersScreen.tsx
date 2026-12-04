import type { Order } from '../../api/types.ts'
import { money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { keys, useMenu, useMenuOrders, useSave, useToday } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

/** "To'landi" after the close (step 7): cash or card transfer; a second tap creates no second payment. */
function MarkPaid({ order }: { order: Order }) {
  const api = useApi()
  const pay = useSave(
    (method: 'cash' | 'card') => api.post<Order>(`/api/cook/orders/${order.id}/payment`, { method }),
    [keys.orders(order.menuId), keys.summary(order.menuId)],
  )
  if (order.status === 'cancelled') return null
  if (order.paidStatus === 'paid') return <small className="muted">{t('paid')}</small>
  return (
    <div className="screen-actions">
      <Button onClick={() => pay.mutate('cash')} busy={pay.isPending}>{t('paidCash')}</Button>
      <Button onClick={() => pay.mutate('card')} busy={pay.isPending}>{t('paidCard')}</Button>
      <ErrorText error={pay.error} />
    </div>
  )
}

/**
 * Buyurtmalar (SPEC "Oshpaz paneli" 5): today's live orders, refreshed every 10 seconds; kitchen count per dish,
 * orders per office, and phone orders added on a customer's behalf. After the close (step 7): a late phone order,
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
            <Button onClick={() => navigation.push({ name: 'order-new', menuId: shownMenuId })}>{closed ? t('addLateOrder') : t('addOrder')}</Button>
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
          <Section title={t('byDish')}>
            {orders.data.dishes.length === 0 && <Empty text={t('noOrders')} />}
            <ul className="list">
              {orders.data.dishes.map((dish) => (
                <li key={dish.menuItemId}>{t('dishQty', { name: dish.name, qty: String(dish.qty) })}</li>
              ))}
            </ul>
          </Section>
          {orders.data.offices.length > 0 && (
            <Section title={t('byOffice')}>
              <ul className="list">
                {orders.data.offices.map((office) => (
                  <li key={office.officeId}>
                    {t('officeTotal', { office: office.name, orders: String(office.orders), sum: money(office.total) })}
                  </li>
                ))}
              </ul>
            </Section>
          )}
          <Section title={t('ordersTitle')}>
            <ul className="list">
              {orders.data.orders.map((order) => (
                <li key={order.id}>
                  <button
                    type="button"
                    className="row-button"
                    onClick={() => navigation.push({ name: 'order-edit', menuId: order.menuId, orderId: order.id })}
                  >
                    <span>
                      <strong style={order.status === 'cancelled' ? { textDecoration: 'line-through' } : undefined}>{order.customerName}</strong>
                      <br />
                      <small className="muted">
                        {order.officeName} · {order.items.map((item) => `${item.name} × ${item.qty}`).join(', ')} · {time(order.createdAt)}
                      </small>
                      {order.comment && (
                        <>
                          <br />
                          <small>{order.comment}</small>
                        </>
                      )}
                    </span>
                    <span>{order.status === 'cancelled' ? t('order_cancelled') : t('sum', { sum: money(order.total) })}</span>
                  </button>
                  {closed && <MarkPaid order={order} />}
                </li>
              ))}
            </ul>
          </Section>
        </>
      )}
    </Screen>
  )
}
