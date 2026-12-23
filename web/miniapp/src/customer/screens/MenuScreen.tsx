import { useQueryClient } from '@tanstack/react-query'
import { useEffect } from 'react'
import type { ReactNode } from 'react'
import type { CustomerMe, CustomerMenu, CustomerMenuDay, CustomerMenuItem } from '../../api/customerTypes.ts'
import type { DishCategory } from '../../api/types.ts'
import { dishCategories } from '../../api/types.ts'
import { addDays, countdown, date, formatPeriod, money, tashkentToday, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { openBotChat, useMainButton } from '../../telegram/sdk.ts'
import { Chips } from '../../ui/Chips.tsx'
import { Hero } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { MenuDayChips } from '../../ui/MenuDayChips.tsx'
import { useHeadingFallback } from '../../ui/focus.ts'
import { menuDayLabel } from '../../ui/menuDay.ts'
import { Button, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { isGone } from '../../ui/helpers.ts'
import { useNow } from '../../ui/useNow.ts'
import { cartFromOrder, cartLines, cartSubtotal, maxQty } from '../cart.ts'
import type { Cart } from '../cart.ts'
import { customerKeys, useCustomerMenu, useCustomerOrder, useMe, useMenuDays } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { DishCard } from '../DishCard.tsx'
import { SetCard } from '../SetCard.tsx'
import { summaryLines } from '../../delivery/terms.ts'
import { LoadError } from '../ui.tsx'
import { BonusBanner } from '../../ui/bonus.tsx'
import { commonBonuses } from '../../ui/bonusText.ts'

type MenuBodyProps = {
  menu: CustomerMenu
  me: CustomerMe | undefined
  editOrderId?: number
  /** This menu opened because the customer has an order for it already. */
  alreadyOrdered: boolean
  /** What "Takrorlash" could not put in the cart. */
  notRepeated?: string
  /** The way out of a closed menu: the button to a day still taking orders. */
  wayOut?: ReactNode
}

/**
 * The customer's order for this menu: the one it was opened to change, else the one the menu names. A cancelled order is
 * none, whoever still names it (the route, a menu read before the cancel): the menu takes a new one.
 */
function useMenuOrder(menu: CustomerMenu, editOrderId?: number) {
  const asked = useCustomerOrder(editOrderId).data
  const id = asked?.status === 'cancelled' ? menu.myOrderId : (editOrderId ?? menu.myOrderId)
  const order = useCustomerOrder(id).data
  return order?.status === 'cancelled' ? { orderId: null, order: undefined } : { orderId: id ?? null, order }
}

function MenuBody({ menu, me, editOrderId, alreadyOrdered, notRepeated, wayOut }: MenuBodyProps) {
  const { carts, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const now = useNow()
  const cart = carts.get(menu.id)
  const { orderId, order } = useMenuOrder(menu, editOrderId)

  // Editing: the cart starts from the existing order (SPEC: a second order opens the existing one instead).
  useEffect(() => {
    if (order?.editable && cart.editingOrderId !== order.id) carts.set(menu.id, cartFromOrder(order))
  }, [order, cart.editingOrderId, carts, menu.id])
  useEffect(() => {
    // The edited order is gone (cancelled): the cart becomes a new order again.
    if (orderId === null && cart.editingOrderId !== null) carts.set(menu.id, { ...cart, editingOrderId: null, original: {}, clientRequestId: null })
  }, [orderId, cart, carts, menu.id])

  const orderLocked = order !== undefined && !order.editable
  const readOnly = preview || !menu.acceptingOrders || orderLocked
  // "You can change it" goes away with the deadline, and is never said about an order whose receipt was accepted.
  const changeable = menu.acceptingOrders && order?.editable === true
  const notice = alreadyOrdered ? (changeable ? t('custCode_already_ordered') : null) : notRepeated ? t('custRepeatPartial', { items: notRepeated }) : null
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
      <Status text={notice} />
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
          <div className="grid min-w-0 gap-0.5">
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
      {!menu.acceptingOrders && (
        <p role="status" className="mb-3 font-semibold">
          {t('custClosedNote')}
        </p>
      )}
      {wayOut && <div className="mb-3">{wayOut}</div>}
      {orderId && order && (
        <Section>
          <p className="mb-1">{changeable ? t('custHaveOrder') : t('custHaveOrderLocked')}</p>
          <Button variant="link" onClick={() => navigation.push({ name: 'order', id: orderId })}>
            {t('custOpenOrder')}
          </Button>
        </Section>
      )}
      {chips.length > 1 && <Chips label={t('custCategories')} items={chips} />}
      {menu.sellMode === 'sets' && <p className="mb-3 text-sm text-tg-hint">{t('custSetsOnly')}</p>}
      {sets.length > 0 && (
        <section id="cat-sets" role="region" aria-labelledby="cat-sets-title" className="mb-5 scroll-mt-[calc(4rem+var(--app-top))]">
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
        <section key={group.category} id={`cat-${group.category}`} role="region" aria-labelledby={`cat-${group.category}-title`} className="mb-5 scroll-mt-[calc(4rem+var(--app-top))]">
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

type MenuScreenProps = { menuId: number | null; editOrderId?: number; notice?: 'already_ordered'; notRepeated?: string }

/** "Ertangi menyuga o'tish": out of a closed or missing menu, to a day still taking orders. */
function OpenDayButton({ day, today }: { day: CustomerMenuDay; today: string }) {
  const navigation = useCustomerNavigation()
  // It leaves with its day, and the focus with it: the new day's heading takes that.
  const block = useHeadingFallback<HTMLDivElement>()
  const label =
    day.date === today
      ? t('custGoToday')
      : day.date === addDays(today, 1)
        ? t('custGoTomorrow')
        : t('custGoDay', { date: formatPeriod('day', day.date, day.date) })
  return (
    <div ref={block} className="grid">
      <Button variant="primary" onClick={() => navigation.replace({ name: 'menu', menuId: day.id })}>
        {label}
      </Button>
    </div>
  )
}

/** No menu to order from: the way to an open day, else when the next menu shows up and where to look meanwhile. */
function NoMenu({ title, wayOut }: { title: string; wayOut?: ReactNode }) {
  const navigation = useCustomerNavigation()
  const bot = useMe().data?.cook.botUsername
  return (
    <Section>
      <div className="flex flex-col items-center text-center">
        <span className="mb-3 grid size-14 place-items-center rounded-full bg-tg-button/15 text-tg-link-ink" aria-hidden="true">
          <Icon name="dish" size={30} />
        </span>
        <p className="text-lg font-bold">{title}</p>
        {!wayOut && <p className="mt-1 text-sm text-tg-hint">{t('custMenuSoon')}</p>}
      </div>
      <div className="mt-4 grid gap-2">
        {wayOut}
        <Button onClick={() => navigation.push({ name: 'dishes' })}>{t('custAllDishes')}</Button>
        {!wayOut && bot && <Button onClick={() => openBotChat(bot)}>{t('locOpenChat')}</Button>}
      </div>
    </Section>
  )
}

/**
 * The menu screen (SPEC "Mijoz Mini App'i" 1): a chip per day with a published menu (today, later days as soon as the
 * cook publishes them, an earlier one still taking orders) and the picked day's menu. It opens the route's menu (the
 * group post's, or the picked chip's). Without one it picks the standard day: the menu the app was opened with while it
 * takes orders, else the first day that does, else today's (also without the day list). An old button's menu is shown
 * too, closed, with its own chip and the way to an open day.
 */
export function MenuScreen({ menuId, editOrderId, notice, notRepeated }: MenuScreenProps) {
  const { launch } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const days = useMenuDays()
  const list = days.data?.menus ?? []
  const today = days.data?.today ?? tashkentToday()
  const accepting = list.filter((day) => day.acceptingOrders)
  const standard = accepting.find((day) => day.id === launch.menuId) ?? accepting[0] ?? list.find((day) => day.date === today) ?? list[0]
  // The day list failed: the launch menu, if it took orders when it was last read.
  const client = useQueryClient()
  const launched = days.isError && launch.menuId !== null ? client.getQueryData<CustomerMenu>(customerKeys.menu(launch.menuId)) : undefined
  const standardId = standard?.id ?? (launched?.acceptingOrders ? launched.id : null)
  const selectedId = menuId ?? standardId

  // The standard day goes into the route like a picked one, once the list is fresh: at its deadline the screen says so and
  // offers the next day instead of turning into another day's menu under the customer's hands.
  const settled = menuId === null && !days.isFetching
  useEffect(() => {
    if (settled && standardId !== null) navigation.replace({ name: 'menu', menuId: standardId })
  }, [settled, standardId, navigation])

  // No day yet: wait for the list (a launch menu id needs none, and may be an older day's post); no list: today's menu.
  const waiting = selectedId === null && days.isPending
  const noDays = selectedId === null && days.data !== undefined
  const menu = useCustomerMenu(selectedId, !waiting && !noDays)
  const me = useMe()
  const missing = isGone(menu.error)
  /** The route's own menu is no longer there (cancelled): it says nothing about today's. */
  const gone = missing && menuId !== null

  const shown = missing ? undefined : menu.data
  const shownId = shown?.id ?? selectedId
  const shownDay = shown?.date ?? list.find((day) => day.id === selectedId)?.date ?? today
  // An old menu is not in the list: its own chip shows which day this is.
  const chips: CustomerMenuDay[] =
    shown && !list.some((day) => day.id === shown.id) ? [shown, ...list].sort((a, b) => a.date.localeCompare(b.date)) : list
  const openDay = missing || shown?.acceptingOrders === false ? accepting.find((day) => day.id !== shownId) : undefined
  const wayOut = openDay && <OpenDayButton day={openDay} today={today} />

  return (
    <Screen title={gone ? t('custTabMenu') : menuTitle(shownDay, today)}>
      {chips.some((day) => day.id !== shownId) && (
        <MenuDayChips
          selected={shownId}
          // The picked day goes into the route: "Barcha taomlar", the cart and back come back to it.
          onSelect={(id) => {
            if (id !== shownId) navigation.replace({ name: 'menu', menuId: id })
          }}
          items={chips.map((day) => ({
            id: day.id,
            label: menuDayLabel(day.date, today),
            state: day.myOrderId ? 'ordered' : !day.acceptingOrders ? 'closed' : undefined,
          }))}
        />
      )}
      {(waiting || (menu.isPending && !noDays)) && <Loading />}
      {noDays || missing ? <NoMenu title={t(gone ? 'custMenuGone' : 'noMenuToday')} wayOut={wayOut} /> : <LoadError query={menu} />}
      {shown && (
        <MenuBody
          key={shown.id}
          menu={shown}
          me={me.data}
          editOrderId={editOrderId}
          alreadyOrdered={notice === 'already_ordered'}
          notRepeated={notRepeated}
          wayOut={wayOut}
        />
      )}
    </Screen>
  )
}
