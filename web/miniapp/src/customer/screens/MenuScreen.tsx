import { useEffect } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerMe, CustomerMenu, CustomerMenuItem } from '../../api/customerTypes.ts'
import type { DishCategory } from '../../api/types.ts'
import { dishCategories } from '../../api/types.ts'
import { countdown, date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, Empty, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { useNow } from '../../ui/useNow.ts'
import { cartFromOrder, cartLines, cartSubtotal, maxQty } from '../cart.ts'
import type { Cart } from '../cart.ts'
import { useCustomerMenu, useCustomerOrder, useMe } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { bonusLine } from '../text.ts'
import { CustomerError } from '../ui.tsx'

function DishCard({ item, qty, max, readOnly, onChange }: { item: CustomerMenuItem; qty: number; max: number; readOnly: boolean; onChange: (qty: number) => void }) {
  const soldOut = item.soldOut && qty === 0
  return (
    <li className="dish-card" data-sold-out={soldOut || undefined}>
      {item.photoUrl && <img src={item.photoUrl} alt="" width={72} height={72} loading="lazy" decoding="async" />}
      <div className="dish-info">
        <h3>{item.name}</h3>
        {item.description && <p className="muted">{item.description}</p>}
        <p>
          <strong>{t('sum', { sum: money(item.price) })}</strong>
          {soldOut ? (
            <span className="sold-out"> · {t('custSoldOut')}</span>
          ) : (
            item.remaining !== null && <span className="muted"> · {t('custLeft', { count: String(item.remaining) })}</span>
          )}
        </p>
      </div>
      {!readOnly && !soldOut && (
        <div className="stepper" role="group" aria-label={item.name}>
          <button type="button" aria-label={t('custLess', { name: item.name })} disabled={qty === 0} onClick={() => onChange(qty - 1)}>
            −
          </button>
          <output aria-live="polite" aria-label={t('custQty', { name: item.name })}>{qty}</output>
          <button type="button" aria-label={t('custMore', { name: item.name })} disabled={qty >= max} onClick={() => onChange(qty + 1)}>
            +
          </button>
        </div>
      )}
    </li>
  )
}

function MenuBody({ menu, me, editOrderId, notice }: { menu: CustomerMenu; me: CustomerMe | undefined; editOrderId?: number; notice?: 'already_ordered' }) {
  const { carts, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const now = useNow()
  const cart = carts.get(menu.id)
  const orderId = editOrderId ?? menu.myOrderId ?? null
  const order = useCustomerOrder(orderId)

  // Editing: the cart starts from the existing order (SPEC: a second order opens the existing one instead).
  useEffect(() => {
    if (order.data && order.data.editable && cart.editingOrderId !== order.data.id) carts.set(menu.id, cartFromOrder(order.data))
  }, [order.data, cart.editingOrderId, carts, menu.id])
  useEffect(() => {
    // The edited order is gone (cancelled): the cart becomes a new order again.
    if (orderId === null && cart.editingOrderId !== null) carts.set(menu.id, { ...cart, editingOrderId: null, original: {}, clientRequestId: null })
  }, [orderId, cart, carts, menu.id])

  const orderLocked = order.data !== undefined && !order.data.editable
  const readOnly = preview || !menu.acceptingOrders || orderLocked
  const editing = cart.editingOrderId !== null
  const subtotal = cartSubtotal(cart, menu)
  const hasLines = cartLines(cart, menu).length > 0
  const left = countdown(menu.deadlineAt, now)

  const setQty = (item: CustomerMenuItem, qty: number) => {
    const lines: Cart['lines'] = { ...cart.lines, [String(item.id)]: Math.max(0, Math.min(qty, maxQty(cart, item))) }
    carts.set(menu.id, { ...cart, lines })
  }

  const next = () => {
    const profile = me?.profile
    navigation.push(profile?.office ? { name: 'cart', menuId: menu.id } : { name: 'onboarding', menuId: menu.id })
  }

  const showButton = !readOnly && hasLines && (!orderId || cart.editingOrderId === orderId)
  const label = editing ? t('custEditButton', { sum: money(subtotal) }) : t('custOrderButton', { sum: money(subtotal) })
  const native = useMainButton(showButton ? { text: label, onClick: next } : null)

  const byCategory = dishCategories
    .map((category: DishCategory) => ({ category, items: menu.items.filter((item) => item.category === category) }))
    .filter((group) => group.items.length > 0)

  return (
    <>
      <Section>
        <p>
          <strong>{date(menu.date)}</strong>
        </p>
        <p aria-live="off">{menu.acceptingOrders && left ? t('deadlineIn', { time: left }) : <strong>{t('acceptClosed')}</strong>}</p>
        {menu.deliveryFrom && menu.deliveryTo && <p>{t('custDelivery', { from: time(menu.deliveryFrom), to: time(menu.deliveryTo) })}</p>}
        {menu.progress?.bonuses.map((bonus) => (
          <p key={bonus.ruleId} className="bonus-line">
            {bonusLine(menu.progress!, bonus)}
          </p>
        ))}
      </Section>
      <Status text={notice === 'already_ordered' ? t('custCode_already_ordered') : null} />
      {!menu.acceptingOrders && <p role="status" className="closed-note">{t('custClosedNote')}</p>}
      {orderId && order.data && (
        <Section>
          <p>{orderLocked ? t('custHaveOrderLocked') : t('custHaveOrder')}</p>
          <Button variant="link" onClick={() => navigation.push({ name: 'order', id: orderId })}>
            {t('custOpenOrder')}
          </Button>
        </Section>
      )}
      {byCategory.map((group) => (
        <Section key={group.category} title={t(`cat_${group.category}`)} labelled>
          <ul className="dish-list">
            {group.items.map((item) => (
              <DishCard
                key={item.id}
                item={item}
                qty={cart.lines[String(item.id)] ?? 0}
                max={maxQty(cart, item)}
                readOnly={readOnly}
                onChange={(qty) => setQty(item, qty)}
              />
            ))}
          </ul>
        </Section>
      ))}
      {showButton && !native && (
        <Button variant="primary" onClick={next}>
          {label}
        </Button>
      )}
    </>
  )
}

/** "Bugungi menyu" (SPEC "Mijoz Mini App'i" 1): the group post's menu, or today's. */
export function MenuScreen({ menuId, editOrderId, notice }: { menuId: number | null; editOrderId?: number; notice?: 'already_ordered' }) {
  const menu = useCustomerMenu(menuId)
  const me = useMe()
  const noMenu = menu.error instanceof ApiError && menu.error.status === 404

  return (
    <Screen title={t('custMenuTitle')}>
      {menu.isPending && <Loading />}
      {noMenu ? <Empty text={t('noMenuToday')} /> : <CustomerError error={menu.error} onRetry={() => void menu.refetch()} />}
      {menu.data && <MenuBody menu={menu.data} me={me.data} editOrderId={editOrderId} notice={notice} />}
    </Screen>
  )
}
