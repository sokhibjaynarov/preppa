import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerMenu, CustomerMe, CustomerPlacedOrder } from '../../api/customerTypes.ts'
import type { PaymentMethod } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { addDays, formatPeriod, money, tashkentToday, time } from '../../format.ts'
import { componentsText } from '../../ui/sets.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Progress } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { List, Row } from '../../ui/list.tsx'
import { CardDetails } from '../../ui/PaymentCard.tsx'
import { Button, Loading, Screen, Section, Segmented, TextArea } from '../../ui/ui.tsx'
import { cartLines, cartSubtotal, emptyCart } from '../cart.ts'
import { AddressPicker } from '../AddressPicker.tsx'
import { customerKeys, useCustomerAddresses, useCustomerMenu, useCustomerOrder, useMe, useMenuDays } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { bonusLine } from '../text.ts'
import { addressDetails, addressTitle } from '../../ui/address.ts'
import { CustomerError } from '../ui.tsx'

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
      <span className="mt-0.5 text-tg-link" aria-hidden="true">
        <Icon name="calendar" size={22} />
      </span>
      <div className="min-w-0">
        <p className="font-bold">{title}</p>
        <p className="text-[13px] text-tg-hint">
          {t('custOrderUntil', { time: time(menu.deadlineAt) })}
          {menu.deliveryFrom && menu.deliveryTo ? ` · ${t('custDelivery', { from: time(menu.deliveryFrom), to: time(menu.deliveryTo) })}` : ''}
        </p>
      </div>
    </div>
  )
}

function CartBody({ menu, me }: { menu: CustomerMenu; me: CustomerMe }) {
  const { api, carts, launch } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const cart = carts.get(menu.id)
  const [changingAddress, setChangingAddress] = useState(false)
  const lines = cartLines(cart, menu)
  const subtotal = cartSubtotal(cart, menu)
  const addresses = useCustomerAddresses(launch.groupRef)
  const editing = useCustomerOrder(cart.editingOrderId)
  // The address of this order: the one chosen here, else the edited order's own copy, else the profile's default.
  const chosen = cart.addressId !== null ? (addresses.data?.find((candidate) => candidate.id === cart.addressId) ?? null) : null
  const kept = cart.editingOrderId !== null ? (editing.data ?? null) : null
  const fallback = me.profile?.address ?? null
  const address = chosen ?? (kept ? { ...kept.address, id: kept.addressId, deliveryFee: kept.deliveryFee } : fallback)
  const deliveryFee = address?.deliveryFee ?? 0
  const progress = menu.progress && address?.kind === 'shared' && menu.progress.addressId === address.id ? menu.progress : null
  // The note is about a shared address's bonus rules; the list says which shared addresses have one (a kept order's copy: by id).
  const hasBonuses =
    address?.kind === 'shared' &&
    ('hasBonuses' in address ? address.hasBonuses : (addresses.data?.find((candidate) => candidate.id === address.id)?.hasBonuses ?? (progress?.bonuses.length ?? 0) > 0))
  // "Karta" only when the cook has a card to transfer to (an edited card order keeps it); a card left in a new cart
  // after the cook removed theirs falls back to cash, and so does any other method a stored cart may still hold.
  const card = me.cook.card ?? null
  const cardOffered = card !== null || (cart.editingOrderId !== null && cart.paymentMethod === 'card')
  const paymentMethod: PaymentMethod = cart.paymentMethod === 'card' && cardOffered ? 'card' : 'cash'
  const payments: PaymentMethod[] = ['cash', ...(cardOffered ? (['card'] as const) : [])]

  const submit = useSave(
    (requestId: string | null) => {
      const body = { items: lines, paymentMethod, comment: cart.comment.trim() || null }
      // A shared address of the group the customer came from is allowed only with its signed ref.
      return cart.editingOrderId !== null
        ? api.put<CustomerPlacedOrder>(`/api/customer/orders/${cart.editingOrderId}`, { ...body, addressId: cart.addressId, group: launch.groupRef })
        : api.post<CustomerPlacedOrder>(`/api/customer/menus/${menu.id}/orders`, {
            clientRequestId: requestId,
            ...body,
            addressId: address?.id ?? null,
            group: launch.groupRef,
          })
    },
    [customerKeys.menus, customerKeys.orders, customerKeys.balance],
    (placed) => {
      carts.set(menu.id, null)
      client.setQueryData(customerKeys.order(placed.order.id), placed.order)
      navigation.replace({ name: 'order', id: placed.order.id, notice: 'placed' })
    },
  )

  const send = () => {
    // The key is made once and stored with the cart before the first try: retries repeat the same request.
    let requestId = cart.clientRequestId
    if (cart.editingOrderId === null && requestId === null) {
      requestId = globalThis.crypto.randomUUID()
      carts.set(menu.id, { ...cart, clientRequestId: requestId })
    }
    submit.mutate(requestId)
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

  const canSend = lines.length > 0 && address !== null && menu.acceptingOrders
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
                  <span className="text-[13px] text-tg-hint">
                    {t('sum', { sum: money(item.price) })} × {line.qty}
                  </span>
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
      <Section title={t('addressLabel')}>
        {address && (
          <>
            <p className="font-semibold">{addressTitle(address.name, address.floor)}</p>
            {addressDetails({ ...address, floor: null }) && <p className="mb-2 text-sm text-tg-hint">{addressDetails({ ...address, floor: null })}</p>}
          </>
        )}
        {progress?.bonuses.map((bonus) => (
          <div key={bonus.ruleId} className="mb-2">
            <Progress value={progress.orders} max={bonus.threshold} label={addressTitle(progress.name, progress.floor)}>
              {bonusLine(progress, bonus)}
            </Progress>
          </div>
        ))}
        {!changingAddress && (
          <Button variant="link" onClick={() => setChangingAddress(true)}>
            {t('custChangeAddress')}
          </Button>
        )}
        {changingAddress && (
          <AddressPicker
            bare
            current={address && 'isDefault' in address ? address : null}
            onSelect={(picked) => carts.set(menu.id, { ...cart, addressId: picked.id })}
            onChosen={() => setChangingAddress(false)}
            onAddNew={() => navigation.push({ name: 'address-form' })}
          />
        )}
      </Section>
      <Section>
        <p>{t('custSubtotal', { sum: money(subtotal) })}</p>
        <p>{t('custDeliveryFee', { sum: money(deliveryFee) })}</p>
        {setSaving > 0 && <p className="text-success">{t('custSetSaved', { sum: money(setSaving) })}</p>}
        {hasBonuses && <p className="mt-1 text-[13px] text-tg-hint">{t('custBonusNote')}</p>}
        <p className="mt-3 border-t border-tg-line pt-3 text-xl font-extrabold">{t('totalSum', { sum: money(subtotal + deliveryFee) })}</p>
      </Section>
      {code !== 'already_ordered' && <CustomerError error={error} onRetry={error && !(error instanceof ApiError) ? send : undefined} />}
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
  const menu = useCustomerMenu(menuId)
  const me = useMe()
  return (
    <Screen title={t('custCartTitle')}>
      {(menu.isPending || me.isPending) && <Loading />}
      <CustomerError error={menu.error ?? me.error} />
      {menu.data && me.data && <CartBody menu={menu.data} me={me.data} />}
    </Screen>
  )
}
