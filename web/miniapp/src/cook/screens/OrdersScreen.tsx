import type * as Api from '../../api/contract.generated.ts'
import type { Order, Today } from '../../api/types.ts'
import { addDays, date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { placeName } from '../../ui/address.ts'
import { StatusPill } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { List, Row } from '../../ui/list.tsx'
import { MenuDayChips } from '../../ui/MenuDayChips.tsx'
import { menuDayLabel } from '../../ui/menuDay.ts'
import type { MenuDayChip } from '../../ui/MenuDayChips.tsx'
import { Button, Empty, ErrorText, LoadError, Loading, Screen } from '../../ui/ui.tsx'
import { sideBySide, twoColumns } from '../../ui/tokens.ts'
import { keys, lastError, useMenu, useMenuOrders, useSave, useToday } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'
import { menuTone, receiptTone, statusTone } from './orderTones.ts'
import { CookBonusLine } from '../../ui/bonus.tsx'
import { countBonuses } from '../../ui/bonusText.ts'

type OrdersDay = MenuDayChip & { date: string }

/**
 * The days the orders switcher offers: an earlier day still taking orders (its deadline extended past midnight), today's
 * menu, then the later published ones (open, closed or delivered); drafts and scheduled menus have no orders yet.
 */
function ordersDays(today: Today): OrdersDay[] {
  const chip = (id: number, day: string, orders: number): OrdersDay => ({ id, date: day, label: menuDayLabel(day, today.date), badge: orders })
  const later = today.upcoming.filter((menu) => menu.status === 'open' || menu.status === 'closed' || menu.status === 'delivered')
  return [
    ...today.stillOpen.map((menu) => chip(menu.id, menu.date, menu.orders)),
    ...(today.menu ? [chip(today.menu.id, today.menu.date, today.orders)] : []),
    ...later.map((menu) => chip(menu.id, menu.date, menu.orders)),
  ]
}

/** Without a picked day: today's menu, else the first later day taking orders, else the first day. */
function defaultDay(today: Today, days: OrdersDay[]): number | undefined {
  if (today.menu) return today.menu.id
  const open = today.upcoming.find((menu) => menu.status === 'open' && days.some((day) => day.id === menu.id))
  return open?.id ?? days[0]?.id
}


/** "To'landi" after the close (step 7): cash or card transfer; a second tap creates no second payment. */
function MarkPaid({ order }: { order: Order }) {
  const api = useApi()
  const pay = useSave(
    (method: 'cash' | 'card') => api.post<Order>(`/api/cook/orders/${order.id}/payment`, { method } satisfies Api.MarkPaidRequest),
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
      <div className={sideBySide}>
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
 * Step 19: a pickup order gets "Tayyor" (the bot tells the customer) and "Berildi"; a taxi order only "Berildi" (no
 * courier takes it). Shown once the order is being prepared (after the close). "Tayyor ✓" stands where its button was:
 * a second tap there must not meet "Berildi", which nothing takes back.
 */
function FulfillmentActions({ order }: { order: Order }) {
  const api = useApi()
  const invalidate = [keys.orders(order.menuId), keys.summary(order.menuId), keys.today]
  const ready = useSave(() => api.post(`/api/cook/orders/${order.id}/ready`), invalidate, undefined, { isDone: () => order.readyAt !== null })
  const handed = useSave(() => api.post(`/api/cook/orders/${order.id}/complete`), invalidate)
  if (order.fulfillment === 'delivery' || (order.status !== 'preparing' && order.status !== 'on_the_way')) return null
  const isReady = order.fulfillment === 'pickup' && order.readyAt !== null
  const canReady = order.fulfillment === 'pickup' && order.status === 'preparing' && !isReady
  return (
    <div className="px-4 pb-3">
      <div className={`${twoColumns} items-center`}>
        {isReady && (
          <span>
            <StatusPill tone="success">{t('orderReadyDone')}</StatusPill>
          </span>
        )}
        {canReady && (
          <Button variant="primary" onClick={() => ready.mutate(undefined)} busy={ready.isPending}>
            {t('orderReady')}
          </Button>
        )}
        <Button onClick={() => handed.mutate(undefined)} busy={handed.isPending}>
          {t('orderHanded')}
        </Button>
      </div>
      {canReady && <p className="mt-1 text-[13px] text-tg-hint">{t('orderReadyHint')}</p>}
      <ErrorText error={lastError(ready, handed)} />
    </div>
  )
}

/**
 * Buyurtmalar (SPEC "Oshpaz paneli" 5): a day switcher (today and the later published days), the day's live orders, refreshed every 10 seconds; kitchen count per dish,
 * orders per address, and phone orders added on a customer's behalf. After the close (step 7): a late phone order,
 * "To'landi" per order, and the deadline summary.
 */
export function OrdersScreen({ menuId }: { menuId?: number }) {
  const navigation = useNavigation()
  const today = useToday()
  const days = today.data ? ordersDays(today.data) : []
  const shownMenuId = menuId ?? (today.data ? defaultDay(today.data, days) : undefined)
  const orders = useMenuOrders(shownMenuId)
  const menu = useMenu(shownMenuId)
  const closed = menu.data?.status === 'closed' || menu.data?.status === 'delivered'
  const shownDate = menu.data?.date ?? days.find((day) => day.id === shownMenuId)?.date

  return (
    <Screen
      title={t('ordersTitle')}
      actions={
        shownMenuId !== undefined ? (
          <>
            {orders.data?.canAddOrder !== false && (
              <Button onClick={() => navigation.push({ name: 'order-new', menuId: shownMenuId })}>
                <Icon name="plus" size={18} />
                {closed ? t('addLateOrder') : t('addOrder')}
              </Button>
            )}
            <Button onClick={() => navigation.push({ name: 'summary', menuId: shownMenuId })}>{t('summaryTitle')}</Button>
          </>
        ) : undefined
      }
    >
      {/* One day only (or a day the switcher does not list, e.g. an old one from the menus list): no switcher. */}
      {(days.length > 1 || (days.length === 1 && days[0]!.id !== shownMenuId)) && (
        <MenuDayChips items={days} selected={shownMenuId ?? null} onSelect={(id) => navigation.replace({ name: 'orders', menuId: id })} />
      )}
      {shownDate && today.data && (
        <div className="mb-3 flex items-center justify-between gap-3">
          <b className="text-lg">{shownDate === addDays(today.data.date, 1) ? t('tomorrowDate', { date: date(shownDate) }) : date(shownDate)}</b>
          {menu.data && <StatusPill tone={menuTone[menu.data.status]}>{t(`status_${menu.data.status}`)}</StatusPill>}
        </div>
      )}
      {(shownMenuId === undefined ? today : orders).isPending && <Loading />}
      {/* Opened on a day (a "Bugun" card, a summary link) the day's own orders still show when "Bugun" fails to load. */}
      <LoadError query={menuId === undefined ? [today, orders, menu] : [orders, menu]} />
      {menuId === undefined && today.data && shownMenuId === undefined && <Empty text={t('noOpenMenu')} />}
      {orders.data && (
        <>
          <div className={`mb-5 ${sideBySide} wrap-normal`}>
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
                      <span className="min-w-0 flex-1">
                        <b className={order.status === 'cancelled' ? 'block text-tg-hint line-through' : 'block'}>{order.customerName}</b>
                        <span className="block text-[13px] leading-snug text-tg-hint">
                          {placeName({ name: order.addressName, hidden: order.address?.hidden })} · {order.items.map((item) => `${item.name} × ${item.qty}`).join(', ')} · {time(order.createdAt)}
                        </span>
                        {order.fulfillment === 'taxi' && (
                          <span className="mt-0.5 block text-[13px] font-semibold">{t(order.customerPaysDriver ? 'orderTaxiCustomerPays' : 'orderTaxiCookPays')}</span>
                        )}
                        {order.comment && <span className="mt-0.5 block text-[13px]">{order.comment}</span>}
                        {order.status !== 'cancelled' && <CookBonusLine counts={countBonuses(order.items)} />}
                        {order.status !== 'cancelled' && (
                          <span className="mt-1.5 flex flex-wrap gap-1.5">
                            <StatusPill tone={statusTone[order.status]}>{t(`order_${order.status}`)}</StatusPill>
                            {order.fulfillment === 'pickup' && <StatusPill tone="accent">{t('orderPickup')}</StatusPill>}
                            {order.fulfillment === 'taxi' && <StatusPill tone="warning">{t('orderTaxi')}</StatusPill>}
                            {order.source === 'site' && <StatusPill tone="accent">{t('orderFromSite')}</StatusPill>}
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
                    <FulfillmentActions order={order} />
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
