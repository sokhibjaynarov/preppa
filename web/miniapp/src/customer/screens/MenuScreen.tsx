import { useEffect } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerMe, CustomerMenu, CustomerMenuItem } from '../../api/customerTypes.ts'
import type { DishCategory } from '../../api/types.ts'
import { dishCategories } from '../../api/types.ts'
import { countdown, date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Chips } from '../../ui/Chips.tsx'
import { Hero, Progress } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { Button, Empty, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { useNow } from '../../ui/useNow.ts'
import { cartFromOrder, cartLines, cartSubtotal, maxQty } from '../cart.ts'
import type { Cart } from '../cart.ts'
import { useCustomerMenu, useCustomerOrder, useMe } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { DishCard } from '../DishCard.tsx'
import { SetCard } from '../SetCard.tsx'
import { addressTitle } from '../../ui/address.ts'
import { bonusLine } from '../text.ts'
import { CustomerError } from '../ui.tsx'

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
    navigation.push(profile?.address ? { name: 'cart', menuId: menu.id } : { name: 'onboarding', menuId: menu.id })
  }

  const showButton = !readOnly && hasLines && (!orderId || cart.editingOrderId === orderId)
  const label = editing ? t('custEditButton', { sum: money(subtotal) }) : t('custOrderButton', { sum: money(subtotal) })
  const native = useMainButton(showButton ? { text: label, onClick: next } : null)

  // Step 17: sets on top ("Faqat set": only them), dishes by category below.
  const sets = menu.items.filter((item) => item.kind === 'set')
  const byCategory = dishCategories
    .map((category: DishCategory) => ({ category, items: menu.items.filter((item) => item.kind !== 'set' && item.category === category) }))
    .filter((group) => group.items.length > 0)
  const chips = [
    ...(sets.length > 0 ? [{ target: 'cat-sets', label: t('custSetsTitle') }] : []),
    ...byCategory.map((group) => ({ target: `cat-${group.category}`, label: t(`cat_${group.category}`) })),
  ]

  return (
    <>
      <p className="-mt-2 mb-3 text-sm text-tg-hint">{date(menu.date)}</p>
      <Hero
        label={menu.acceptingOrders && left ? t('deadlineLeftLabel') : undefined}
        value={<span aria-live="off">{menu.acceptingOrders && left ? left : t('acceptClosed')}</span>}
        aside={
          menu.deliveryFrom && menu.deliveryTo ? (
            <span className="inline-flex items-center gap-1.5">
              <Icon name="truck" size={18} />
              {t('custDelivery', { from: time(menu.deliveryFrom), to: time(menu.deliveryTo) })}
            </span>
          ) : undefined
        }
      />
      {menu.progress && menu.progress.bonuses.length > 0 && (
        <div className="mb-3 grid gap-3 rounded-card bg-success/10 p-3">
          {menu.progress.bonuses.map((bonus) => (
            <Progress key={bonus.ruleId} value={menu.progress!.orders} max={bonus.threshold} label={addressTitle(menu.progress!.name, menu.progress!.floor)}>
              {bonusLine(menu.progress!, bonus)}
            </Progress>
          ))}
        </div>
      )}
      <Status text={notice === 'already_ordered' ? t('custCode_already_ordered') : null} />
      {!menu.acceptingOrders && (
        <p role="status" className="mb-3 font-semibold">
          {t('custClosedNote')}
        </p>
      )}
      {orderId && order.data && (
        <Section>
          <p className="mb-1">{orderLocked ? t('custHaveOrderLocked') : t('custHaveOrder')}</p>
          <Button variant="link" onClick={() => navigation.push({ name: 'order', id: orderId })}>
            {t('custOpenOrder')}
          </Button>
        </Section>
      )}
      {chips.length > 1 && <Chips label={t('custCategories')} items={chips} />}
      {menu.sellMode === 'sets' && <p className="mb-3 text-sm text-tg-hint">{t('custSetsOnly')}</p>}
      {sets.length > 0 && (
        <section id="cat-sets" role="region" aria-labelledby="cat-sets-title" className="mb-5 scroll-mt-16">
          <h2 id="cat-sets-title" className="text-lg font-extrabold">
            {t('custSetsTitle')}
          </h2>
          <p className="mb-2 text-[13px] text-tg-hint">{t('custSetsHint')}</p>
          <ul className="grid gap-3">
            {sets.map((item) => (
              <SetCard
                key={item.id}
                item={item}
                qty={cart.lines[String(item.id)] ?? 0}
                max={maxQty(cart, item)}
                readOnly={readOnly}
                onChange={(qty) => setQty(item, qty)}
                onOpen={() => navigation.push({ name: 'set', menuId: menu.id, id: item.id })}
              />
            ))}
          </ul>
        </section>
      )}
      {sets.length > 0 && byCategory.length > 0 && <h2 className="mb-2 text-xl font-extrabold">{t('custDishesAlone')}</h2>}
      {byCategory.map((group) => (
        <section key={group.category} id={`cat-${group.category}`} role="region" aria-labelledby={`cat-${group.category}-title`} className="mb-5 scroll-mt-16">
          <h2 id={`cat-${group.category}-title`} className="mb-2 text-lg font-extrabold">
            {t(`cat_${group.category}`)}
          </h2>
          <ul className="grid gap-3">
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
        </section>
      ))}
      {showButton && !native && <div className="h-16" aria-hidden="true" />}
      {showButton && !native && (
        <div className="fixed inset-x-0 bottom-[calc(64px+env(safe-area-inset-bottom))] z-10 mx-auto max-w-160 px-3">
          <Button variant="primary" onClick={next}>
            {label}
          </Button>
        </div>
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
