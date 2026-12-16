import { useEffect } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerMe, CustomerMenu, CustomerMenuItem } from '../../api/customerTypes.ts'
import type { DishCategory } from '../../api/types.ts'
import { dishCategories } from '../../api/types.ts'
import { addDays, countdown, date, formatPeriod, money, tashkentToday, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Chips } from '../../ui/Chips.tsx'
import { Hero } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { MenuDayChips } from '../../ui/MenuDayChips.tsx'
import { menuDayLabel } from '../../ui/menuDay.ts'
import { Button, Empty, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { useNow } from '../../ui/useNow.ts'
import { cartFromOrder, cartLines, cartSubtotal, maxQty } from '../cart.ts'
import type { Cart } from '../cart.ts'
import { useCustomerMenu, useCustomerOrder, useMe, useMenuDays } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { DishCard } from '../DishCard.tsx'
import { SetCard } from '../SetCard.tsx'
import { summaryLines } from '../../delivery/terms.ts'
import { CustomerError } from '../ui.tsx'
import { BonusBanner } from '../../ui/bonus.tsx'
import { commonBonuses } from '../../ui/bonusText.ts'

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
    // Step 19: a customer without an address who picks up (the cook offers pickup) goes straight to the cart.
    const pickupOnly = profile && !profile.address && me?.cook.delivery?.pickup && cart.pickup === true
    navigation.push(profile?.address || pickupOnly ? { name: 'cart', menuId: menu.id } : { name: 'onboarding', menuId: menu.id })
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
      <div className="-mt-2 mb-3 flex items-center justify-between gap-3">
        <p className="text-sm text-tg-hint">{date(menu.date)}</p>
        <Button variant="link" onClick={() => navigation.push({ name: 'dishes' })}>
          {t('custAllDishes')}
          <Icon name="chevron" size={16} />
        </Button>
      </div>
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
      {me?.cook.delivery && (
        // Step 19 (C1): the cook's delivery terms in plain sentences, the same for every address.
        <section aria-labelledby="delivery-terms" className="mb-3 flex gap-2.5 rounded-card bg-tg-section p-3.5">
          <span className="mt-0.5 shrink-0 text-tg-link" aria-hidden="true">
            <Icon name="truck" size={20} />
          </span>
          <div className="grid min-w-0 gap-0.5 break-words">
            <h2 id="delivery-terms" className="text-sm font-bold text-tg-hint">
              {t('custDeliveryTermsTitle')}
            </h2>
            {summaryLines(me.cook.delivery).map((line) => (
              <p key={line} className="text-sm">
                {line}
              </p>
            ))}
          </div>
        </section>
      )}
      <BonusBanner names={commonBonuses(menu.items)} />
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

/** "Bugungi menyu" / "Ertangi menyu" / "8-dekabr menyusi": the title of the shown menu's day. */
function menuTitle(day: string, today: string): string {
  if (day === today) return t('custMenuTitle')
  if (day === addDays(today, 1)) return t('custMenuTomorrow')
  return t('custMenuOtherDay', { date: formatPeriod('day', day, day) })
}

/**
 * The menu screen (SPEC "Mijoz Mini App'i" 1): a chip per day with a published menu (today, later days as soon as the
 * cook publishes them, an earlier one still taking orders) and the picked day's menu. It opens the route's menu (the
 * group post's, or the picked chip's), else the first day still taking orders, else today's. Without the day list it
 * falls back to today's menu.
 */
export function MenuScreen({ menuId, editOrderId, notice }: { menuId: number | null; editOrderId?: number; notice?: 'already_ordered' }) {
  const navigation = useCustomerNavigation()
  const days = useMenuDays()
  const list = days.data?.menus ?? []
  const selectedId = menuId ?? list.find((day) => day.acceptingOrders)?.id ?? list.find((day) => day.date === days.data?.today)?.id ?? list[0]?.id ?? null
  // No day yet: wait for the list (a launch menu id needs none, and may be an older day's post); no list: today's menu.
  const waiting = selectedId === null && days.isPending
  const noDays = selectedId === null && days.data !== undefined
  const menu = useCustomerMenu(selectedId, !waiting && !noDays)
  const me = useMe()
  const noMenu = noDays || (menu.error instanceof ApiError && menu.error.status === 404)
  const today = days.data?.today ?? tashkentToday()

  return (
    <Screen title={menuTitle(menu.data?.date ?? list.find((day) => day.id === selectedId)?.date ?? today, today)}>
      {list.length > 1 && (
        <MenuDayChips
          selected={menu.data?.id ?? selectedId}
          // The picked day goes into the route: "Barcha taomlar", the cart and back come back to it.
          onSelect={(id) => {
            if (id !== selectedId) navigation.replace({ name: 'menu', menuId: id })
          }}
          items={list.map((day) => ({
            id: day.id,
            label: menuDayLabel(day.date, today),
            state: day.myOrderId ? 'ordered' : !day.acceptingOrders ? 'closed' : undefined,
          }))}
        />
      )}
      {(waiting || (menu.isPending && !noDays)) && <Loading />}
      {noMenu ? <Empty text={t('noMenuToday')} /> : <CustomerError error={menu.error} onRetry={() => void menu.refetch()} />}
      {menu.data && <MenuBody key={menu.data.id} menu={menu.data} me={me.data} editOrderId={editOrderId} notice={notice} />}
    </Screen>
  )
}
