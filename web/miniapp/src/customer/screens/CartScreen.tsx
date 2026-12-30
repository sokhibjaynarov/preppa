import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import { ApiError, refusedWith } from '../../api/client.ts'
import type { CustomerMenu, CustomerMe, CustomerPlacedOrder } from '../../api/customerTypes.ts'
import type { PaymentMethod } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { addDays, formatPeriod, money, tashkentToday, time } from '../../format.ts'
import { componentsText } from '../../ui/sets.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Progress } from '../../ui/display.tsx'
import { keepsDelivery, placedDelivery } from '../../delivery/placed.ts'
import { freeHint, km, quote } from '../../delivery/terms.ts'
import { googleDirectionsUrl } from '../../courier/mapLinks.ts'
import { Icon } from '../../ui/Icon.tsx'
import { List, Row } from '../../ui/list.tsx'
import { BonusNote, BonusTotals } from '../../ui/bonus.tsx'
import { countBonuses } from '../../ui/bonusText.ts'
import { CardDetails } from '../../ui/PaymentCard.tsx'
import { Alert, Button, Empty, Loading, Screen, Section, Segmented, TextArea } from '../../ui/ui.tsx'
import { cartFromOrder, cartLines, cartSubtotal, emptyCart } from '../cart.ts'
import { AddressPicker } from '../AddressPicker.tsx'
import { customerKeys, useCustomerAddresses, useCustomerMenu, useCustomerOrder, useMe, useMenuDays } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { addressDetails, addressTitle } from '../../ui/address.ts'
import { useSwapFocus } from '../../ui/focus.ts'
import { isGone } from '../../ui/helpers.ts'
import { CustomerError, LoadError } from '../ui.tsx'

/** "Ertaga, 6-dekabr uchun buyurtma · Qabul 11:00 gacha": with menus of several days the customer never orders for the wrong one. */
function OrderDay({ menu }: { menu: CustomerMenu }) {
  const today = useMenuDays().data?.today ?? tashkentToday()
  const day = formatPeriod('day', menu.date, menu.date)
  const title =
    menu.date === today
      ? t('custOrderForToday', { date: day })
      : menu.date === addDays(today, 1)
        ? t('custOrderForTomorrow', { date: day })
        : t('custOrderForDay', { date: day })
  return (
    <div className="mb-3 flex items-start gap-3 rounded-card bg-tg-button/15 p-3.5">
      <span className="mt-0.5 text-tg-link-ink" aria-hidden="true">
        <Icon name="calendar" size={22} />
      </span>
      <div className="min-w-0">
        <p className="font-bold">{title}</p>
        <p className="text-[13px]">
          {menu.acceptingOrders ? t('custOrderUntil', { time: time(menu.deadlineAt) }) : t('acceptClosed')}
          {menu.deliveryFrom && menu.deliveryTo ? ` · ${t('custDelivery', { from: time(menu.deliveryFrom), to: time(menu.deliveryTo) })}` : ''}
        </p>
      </div>
    </div>
  )
}

/** The refusals that mean the cook's delivery terms are not what this cart was counted with any more. */
const termsChanged = ['cost_changed', 'outside_radius', 'delivery_point_required', 'pickup_unavailable']

function CartBody({ menu, me }: { menu: CustomerMenu; me: CustomerMe }) {
  const { api, carts, launch } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const cart = carts.get(menu.id)
  const [changingAddress, setChangingAddress] = useState(false)
  const { opener, inside } = useSwapFocus<HTMLHeadingElement>(changingAddress)
  const lines = cartLines(cart, menu)
  const subtotal = cartSubtotal(cart, menu)
  const addresses = useCustomerAddresses(launch.groupRef)
  // The order this cart changes; `CartScreen` waits for it.
  const editing = useCustomerOrder(cart.editingOrderId)
  const kept = cart.editingOrderId !== null ? (editing.data ?? null) : null
  // The address of this order: the one chosen here, else the edited order's own copy, else the profile's default. A chosen
  // one that the list does not hold (loading, failed, or deleted meanwhile) is never quietly replaced by another.
  const chosen = cart.addressId !== null ? (addresses.data?.find((candidate) => candidate.id === cart.addressId) ?? null) : null
  const unknownAddress = cart.addressId !== null && chosen === null
  const pickingAddress = changingAddress || (unknownAddress && addresses.data !== undefined)
  const fallback = me.profile?.address ?? null
  const keptAddress = kept && kept.fulfillment !== 'pickup' && kept.addressId !== null ? { ...kept.address, id: kept.addressId } : null
  const address = unknownAddress ? null : (chosen ?? keptAddress ?? fallback)
  // Step 19: the cook's terms (the same for every address) and how the customer gets the order.
  const terms = me.cook.delivery ?? null
  const pickupOffered = terms?.pickup != null || kept?.fulfillment === 'pickup'
  const pickup = pickupOffered && (cart.pickup ?? kept?.fulfillment === 'pickup')
  // Km from the kitchen (the server's, 0.1 km): the chosen address's, else the kept order's, else the default's.
  const placeKm = chosen ? (chosen.distanceKm ?? null) : keptAddress ? (kept?.deliveryKm ?? null) : (fallback?.distanceKm ?? null)
  const portions = lines.reduce((sum, line) => sum + line.qty, 0)
  // No fee (and no total) for an address that is not known yet.
  const priced = pickup || !unknownAddress
  const addressId = pickup ? null : (address?.id ?? null)
  // What the server said this very order costs (409 `cost_changed`): it is shown and sent next, whatever the terms read here
  // say, so the next try is not refused for the same reason.
  const [told, setTold] = useState<{ order: string; cost: Api.OrderCost } | null>(null)
  const thisOrder = JSON.stringify([lines, pickup, addressId])
  const delivery =
    told?.order === thisOrder
      ? placedDelivery({
          fulfillment: pickup ? 'pickup' : told.cost.customerPaysDriver ? 'taxi' : 'delivery',
          deliveryFee: told.cost.total - subtotal,
          deliveryKm: placeKm,
          customerPaysDriver: told.cost.customerPaysDriver,
        })
      : kept && keepsDelivery(kept, { pickup, addressId, lines })
        ? placedDelivery(kept)
        : terms && priced
          ? quote(terms, { pickup, distanceKm: placeKm, subtotal, portions })
          : null
  const distanceKm = delivery?.distanceKm ?? placeKm
  const deliveryFee = delivery?.fee ?? 0
  const hint = terms && delivery && !pickup && delivery.kind !== 'outside' && delivery.kind !== 'free' ? freeHint(terms, subtotal, portions) : null
  const blockedDelivery = !pickup && (delivery?.kind === 'outside' || delivery?.kind === 'needs_point')
  const choosePickup = () => carts.set(menu.id, { ...cart, pickup: true })
  // "Karta" only when the cook has a card to transfer to (an edited card order keeps it); a card left in a new cart
  // after the cook removed theirs falls back to cash, and so does any other method a stored cart may still hold.
  const card = me.cook.card ?? null
  const cardOffered = card !== null || (cart.editingOrderId !== null && cart.paymentMethod === 'card')
  const paymentMethod: PaymentMethod = cart.paymentMethod === 'card' && cardOffered ? 'card' : 'cash'
  const payments: PaymentMethod[] = ['cash', ...(cardOffered ? (['card'] as const) : [])]

  const submit = useSave(
    ({ requestId }: { requestId: string | null; order: string }) => {
      const body = {
        items: lines,
        paymentMethod,
        comment: cart.comment.trim() || null,
        fulfillment: pickup ? ('pickup' as const) : ('delivery' as const),
        // What the customer agrees to by pressing the button; another cost by now is refused, not charged.
        expected: delivery && { total: subtotal + delivery.fee, customerPaysDriver: delivery.customerPaysDriver },
      }
      // A shared address of the group the customer came from is allowed only with its signed ref.
      return cart.editingOrderId !== null
        ? api.put<CustomerPlacedOrder>(`/api/customer/orders/${cart.editingOrderId}`, {
            ...body,
            addressId: pickup ? null : cart.addressId,
            group: launch.groupRef,
            expectedVersion: cart.orderVersion,
          } satisfies Api.CustomerChangeOrderRequest)
        : api.post<CustomerPlacedOrder>(`/api/customer/menus/${menu.id}/orders`, {
            clientRequestId: requestId!,
            ...body,
            addressId,
            group: launch.groupRef,
            webCart: cart.webCart ?? null,
          } satisfies Api.CustomerPlaceOrderRequest)
    },
    [customerKeys.menus, customerKeys.orders, customerKeys.balance],
    (placed) => {
      carts.set(menu.id, null)
      client.setQueryData(customerKeys.order(placed.order.id), placed.order)
      navigation.replace({ name: 'order', id: placed.order.id, notice: 'placed' })
    },
    {
      failed: async (failure, sent) => {
        // This cart's key belongs to an order cancelled since: the next try is a new request.
        if (refusedWith(failure, 'request_id_in_use')) carts.set(menu.id, { ...carts.get(menu.id), clientRequestId: null })
        if (refusedWith(failure, 'cost_changed')) setTold({ order: sent.order, cost: failure.body.cost as Api.OrderCost })
        if (termsChanged.some((code) => refusedWith(failure, code))) {
          await Promise.all([customerKeys.me, customerKeys.allAddresses].map((queryKey) => client.invalidateQueries({ queryKey })))
        }
        if (refusedWith(failure, 'order_changed')) {
          // Changed by the cook or on another device since the cart was filled: the cart starts again from the order as it is.
          void client.invalidateQueries({ queryKey: customerKeys.menus })
          const now = await editing.refetch()
          if (now.isSuccess) carts.set(menu.id, cartFromOrder(now.data))
        }
      },
    },
  )

  const send = () => {
    // The key is made once and stored with the cart before the first try: retries repeat the same request.
    let requestId = cart.clientRequestId
    if (cart.editingOrderId === null && requestId === null) {
      requestId = globalThis.crypto.randomUUID()
      carts.set(menu.id, { ...cart, clientRequestId: requestId })
    }
    submit.mutate({ requestId, order: thisOrder })
  }

  const error = submit.error
  const code = error instanceof ApiError ? error.code : null
  useEffect(() => {
    if (!(error instanceof ApiError)) return
    if (code === 'already_ordered' && typeof error.body.existingOrderId === 'number') {
      // One order per menu: open the existing one for editing instead of creating another.
      carts.set(menu.id, emptyCart)
      void client.invalidateQueries({ queryKey: customerKeys.menus })
      navigation.replace({ name: 'menu', menuId: menu.id, editOrderId: error.body.existingOrderId, notice: 'already_ordered' })
    } else if (code === 'profile_required' || code === 'address_required') {
      navigation.replace({ name: 'onboarding', menuId: menu.id })
    } else if (code === 'sold_out') {
      void client.invalidateQueries({ queryKey: customerKeys.menus })
    }
  }, [error, code, carts, client, menu.id, navigation])
  // The cart says these two itself, next to the address, once it has read the terms again.
  const said = code === 'already_ordered' || (blockedDelivery && (code === 'outside_radius' || code === 'delivery_point_required'))
  const soldOutIds = code === 'sold_out' && error instanceof ApiError && Array.isArray(error.body.menuItemIds) ? (error.body.menuItemIds as number[]) : []
  // Step 17: why a line ran out — a set through one of its dishes says which ("Non tugadi").
  const soldOutLines =
    code === 'sold_out' && error instanceof ApiError && Array.isArray(error.body.soldOutLines)
      ? (error.body.soldOutLines as { menuItemId: number; reason: string | null }[])
      : []
  const soldOutLine = (menuItemId: number) => {
    const reason = soldOutLines.find((line) => line.menuItemId === menuItemId)?.reason
    return reason && reason !== 'set' ? t('custSoldOutBecause', { name: reason }) : t('custSoldOutLine')
  }
  // What the sets in the cart save against their dishes one by one.
  const setSaving = lines.reduce((sum, line) => sum + line.qty * (menu.items.find((item) => item.id === line.menuItemId)?.saving ?? 0), 0)

  // A delivery waits for the address list: without it the customer could not see or change where the order goes.
  const canSend = lines.length > 0 && (pickup || (addresses.data !== undefined && address !== null && !blockedDelivery)) && menu.acceptingOrders
  const label = t(cart.editingOrderId !== null ? 'custSaveChanges' : 'custConfirm', { sum: money(subtotal + deliveryFee) })
  const native = useMainButton(canSend ? { text: label, onClick: send, loading: submit.isPending } : null)

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        if (canSend) send()
      }}
    >
      <OrderDay menu={menu} />
      <h2 className="sr-only">{t('custCartItems')}</h2>
      <List>
        {lines.map((line) => {
          const item = menu.items.find((candidate) => candidate.id === line.menuItemId)!
          return (
            <Row key={line.menuItemId}>
              <div className="flex items-center gap-3">
                <span className="min-w-0 flex-1">
                  <b className="block">{item.name}</b>
                  {item.kind === 'set' && item.components && (
                    <span className="block text-[13px] text-tg-hint">{t('custSetLine', { items: componentsText(item.components) })}</span>
                  )}
                  <span className="text-[13px]">
                    {t('sum', { sum: money(item.price) })} × {line.qty}
                  </span>
                  <BonusNote names={item.bonuses} />
                  {soldOutIds.includes(item.id) && <strong className="block text-sm text-tg-danger">{soldOutLine(item.id)}</strong>}
                </span>
                <span className="shrink-0 font-bold">{t('sum', { sum: money(line.qty * item.price) })}</span>
              </div>
            </Row>
          )
        })}
        <li className="px-2 py-1">
          <Button variant="link" onClick={() => navigation.back()}>
            <Icon name="edit" size={18} />
            {t('custChangeDishes')}
          </Button>
        </li>
      </List>
      <Section title={pickupOffered ? undefined : t('addressLabel')}>
        {pickupOffered && (
          <Segmented
            label={t('custHowToGet')}
            value={pickup ? 'pickup' : 'delivery'}
            onChange={(picked) => carts.set(menu.id, { ...cart, pickup: picked === 'pickup' })}
            options={[
              { value: 'delivery', label: t('custFulfillDelivery') },
              { value: 'pickup', label: t('custFulfillPickup') },
            ]}
          />
        )}
        {pickup && terms?.pickup ? (
          <div className="grid gap-0.5">
            <p className="text-sm text-tg-hint">{t('custPickupPlace')}</p>
            <p className="font-semibold">{terms.pickup.text}</p>
            {terms.pickup.landmark && <p className="text-sm text-tg-hint">{terms.pickup.landmark}</p>}
            {terms.pickup.note && <p className="text-sm">{terms.pickup.note}</p>}
            {terms.pickup.point && (
              <a className="inline-flex min-h-11 items-center font-semibold text-tg-link" href={googleDirectionsUrl(terms.pickup.point.lat, terms.pickup.point.lng) ?? undefined} target="_blank" rel="noreferrer">
                <Icon name="location" size={18} />
                {t('custOpenMap')}
              </a>
            )}
          </div>
        ) : pickup ? (
          <p className="font-semibold">{kept?.address.name ?? t('custFulfillPickup')}</p>
        ) : (
          <>
            {address && (
              <>
                <p className="font-semibold">{addressTitle(address.name, address.floor)}</p>
                {addressDetails({ ...address, floor: null }) && <p className="mb-2 text-sm text-tg-hint">{addressDetails({ ...address, floor: null })}</p>}
              </>
            )}
            {delivery?.kind === 'outside' && terms?.maxRadiusKm != null && distanceKm !== null && (
              <div role="alert" className="my-2 grid gap-1 rounded-control bg-tg-danger/10 p-3">
                <b className="text-tg-danger-ink">{t('custOutsideTitle')}</b>
                <p className="text-sm">{t('custOutsideText', { km: km(distanceKm, true), radius: km(terms.maxRadiusKm) })}</p>
                {pickupOffered && (
                  <Button variant="primary" onClick={choosePickup}>
                    {t('custChoosePickup')}
                  </Button>
                )}
              </div>
            )}
            {delivery?.kind === 'needs_point' && (
              <p role="alert" className="my-2 rounded-control bg-tg-danger/10 p-3 text-sm">
                {t('custNeedsPoint')}
              </p>
            )}
            {unknownAddress && addresses.data && <Alert text={t('code_address_not_found')} />}
            {pickingAddress ? (
              <AddressPicker
                bare
                headingRef={inside}
                current={chosen ?? (keptAddress || unknownAddress ? null : fallback)}
                onSelect={(picked) => carts.set(menu.id, { ...cart, addressId: picked.id })}
                onChosen={() => setChangingAddress(false)}
                onAddNew={() => navigation.push({ name: 'address-form', menuId: menu.id })}
              />
            ) : addresses.isError && !addresses.data ? (
              <LoadError query={addresses} />
            ) : address || addresses.data ? (
              <Button ref={opener} variant="link" onClick={() => setChangingAddress(true)}>
                {t('custChangeAddress')}
              </Button>
            ) : (
              <Loading />
            )}
          </>
        )}
      </Section>
      <Section>
        <TextArea label={t('custComment')} value={cart.comment} onChange={(comment) => carts.set(menu.id, { ...cart, comment })} />
        <Segmented
          label={t('payment')}
          value={paymentMethod}
          onChange={(picked: PaymentMethod) => carts.set(menu.id, { ...cart, paymentMethod: picked })}
          options={payments.map((value) => ({ value, label: t(`pay_${value}`) }))}
        />
        {paymentMethod === 'card' && card && (
          <>
            <CardDetails card={card} />
            <p className="mt-2 text-[13px] text-tg-hint">{t('transferHint')}</p>
          </>
        )}
      </Section>
      <Section>
        <BonusTotals counts={countBonuses(lines.map((line) => ({ qty: line.qty, bonuses: menu.items.find((item) => item.id === line.menuItemId)?.bonuses })))} />
        <p>{t('custSubtotal', { sum: money(subtotal) })}</p>
        {pickup ? (
          <p>{t('custCartPickupFree')}</p>
        ) : delivery?.kind === 'taxi' ? (
          <>
            <p>{t('custCartTaxi')}</p>
            <p className="text-[13px] text-tg-hint">{t('custCartTaxiNote')}</p>
          </>
        ) : delivery?.kind === 'free' ? (
          <p className="font-semibold text-success">{t('custCartDeliveryFree')}</p>
        ) : delivery?.kind === 'fee' ? (
          <p>{distanceKm !== null && terms?.mode === 'distance' ? t('custCartDeliveryKm', { km: km(distanceKm, true), sum: t('sum', { sum: money(deliveryFee) }) }) : t('custDeliveryFee', { sum: money(deliveryFee) })}</p>
        ) : null}
        {hint && (
          <div className="my-2">
            <Progress value={hint.progress} max={hint.target} label={t('custFreeProgress')}>
              {hint.portions !== null && hint.progress === portions && hint.target === terms?.freeFromPortions
                ? t('custFreeLeftPortions', { portions: String(hint.portions) })
                : t('custFreeLeftSum', { sum: t('sum', { sum: money(hint.sum ?? 0) }) })}
            </Progress>
          </div>
        )}
        {setSaving > 0 && <p className="text-success">{t('custSetSaved', { sum: money(setSaving) })}</p>}
        {priced && <p className="mt-3 border-t border-tg-line pt-3 text-xl font-extrabold">{t('totalSum', { sum: money(subtotal + deliveryFee) })}</p>}
      </Section>
      {code === 'request_id_in_use' ? (
        <Alert text={t('orderCancelledSince')} />
      ) : (
        !said && <CustomerError error={error} onRetry={error && !(error instanceof ApiError) ? send : undefined} />
      )}
      {/* The deadline passed while the cart was open: the button is gone, and this says why. */}
      {!menu.acceptingOrders && !error && <Alert text={t('code_menu_closed')} />}
      {blockedDelivery && lines.length > 0 && menu.acceptingOrders && (
        <>
          <div className="h-16" aria-hidden="true" />
          <div className="fixed inset-x-0 bottom-[calc(64px+env(safe-area-inset-bottom))] z-10 mx-auto max-w-160 px-4">
            <Button variant="primary" disabled>
              {t('custCannotDeliver')}
            </Button>
          </div>
        </>
      )}
      {canSend && !native && (
        <>
          <div className="h-16" aria-hidden="true" />
          <div className="fixed inset-x-0 bottom-[calc(64px+env(safe-area-inset-bottom))] z-10 mx-auto max-w-160 px-3">
            <Button variant="primary" type="submit" busy={submit.isPending}>
              {label}
            </Button>
          </div>
        </>
      )}
    </form>
  )
}

/** "Savat va tasdiqlash" (SPEC "Mijoz Mini App'i" 3). */
export function CartScreen({ menuId }: { menuId: number }) {
  const { carts } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const menu = useCustomerMenu(menuId)
  const me = useMe()
  // An order that is being changed has its own address and delivery price: without it the cart would show the usual ones.
  const editing = useCustomerOrder(carts.get(menuId).editingOrderId)
  const reads = [menu, me, ...(carts.get(menuId).editingOrderId !== null ? [editing] : [])]
  if (isGone(menu.error)) {
    return (
      <Screen title={t('custCartTitle')}>
        <Empty text={t('custMenuGone')} />
        <Button block onClick={() => navigation.tab('menu')}>
          {t('custBackToMenu')}
        </Button>
      </Screen>
    )
  }
  return (
    <Screen title={t('custCartTitle')}>
      {reads.some((read) => read.isPending) && <Loading />}
      <LoadError query={reads.find((read) => read.data === undefined) ?? menu} />
      {menu.data && me.data && reads.every((read) => read.data !== undefined) && <CartBody menu={menu.data} me={me.data} />}
    </Screen>
  )
}
