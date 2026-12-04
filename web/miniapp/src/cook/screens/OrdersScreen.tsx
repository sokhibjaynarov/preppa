import { money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { useMenuOrders, useToday } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/**
 * Buyurtmalar (SPEC "Oshpaz paneli" 5): today's live orders, refreshed every 10 seconds; kitchen count per dish,
 * orders per office, and phone orders added on a customer's behalf.
 */
export function OrdersScreen({ menuId }: { menuId?: number }) {
  const navigation = useNavigation()
  const today = useToday(menuId === undefined)
  const shownMenuId = menuId ?? today.data?.menu?.id
  const orders = useMenuOrders(shownMenuId)

  return (
    <Screen
      title={t('ordersTitle')}
      actions={
        shownMenuId !== undefined ? (
          <Button onClick={() => navigation.push({ name: 'order-new', menuId: shownMenuId })}>{t('addOrder')}</Button>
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
                </li>
              ))}
            </ul>
          </Section>
        </>
      )}
    </Screen>
  )
}
