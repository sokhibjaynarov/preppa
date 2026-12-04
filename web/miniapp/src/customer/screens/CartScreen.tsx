import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerMenu, CustomerMe, CustomerPlacedOrder } from '../../api/customerTypes.ts'
import type { PaymentMethod } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, Loading, Screen, Section, Select, TextArea } from '../../ui/ui.tsx'
import { cartLines, cartSubtotal, emptyCart } from '../cart.ts'
import { OfficePicker } from '../OfficePicker.tsx'
import { customerKeys, useCustomerMenu, useMe } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { bonusLine, officeLabel } from '../text.ts'
import { CustomerError } from '../ui.tsx'

function CartBody({ menu, me }: { menu: CustomerMenu; me: CustomerMe }) {
  const { api, carts, launch } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const cart = carts.get(menu.id)
  const [changingOffice, setChangingOffice] = useState(false)
  const lines = cartLines(cart, menu)
  const subtotal = cartSubtotal(cart, menu)
  const office = me.profile?.office ?? null
  const deliveryFee = office?.deliveryFee ?? 0
  const payments: PaymentMethod[] = me.cook.creditAllowed || cart.paymentMethod === 'credit' ? ['cash', 'card', 'credit'] : ['cash', 'card']

  const submit = useSave(
    (requestId: string | null) => {
      const body = { items: lines, paymentMethod: cart.paymentMethod, comment: cart.comment.trim() || null }
      return cart.editingOrderId !== null
        ? api.put<CustomerPlacedOrder>(`/api/customer/orders/${cart.editingOrderId}`, body)
        : api.post<CustomerPlacedOrder>(`/api/customer/menus/${menu.id}/orders`, { clientRequestId: requestId, ...body })
    },
    [customerKeys.menus, customerKeys.orders, customerKeys.balance],
    (placed) => {
      carts.set(menu.id, null)
      client.setQueryData(customerKeys.order(placed.order.id), placed.order)
      navigation.replace({ name: 'order', id: placed.order.id, notice: placed.creditLimitExceeded ? 'credit_limit' : 'placed' })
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
    } else if (code === 'profile_required' || code === 'office_required') {
      navigation.replace({ name: 'onboarding', menuId: menu.id })
    } else if (code === 'sold_out') {
      void client.invalidateQueries({ queryKey: customerKeys.menus })
    }
  }, [error, code, carts, client, menu.id, navigation])
  const soldOutIds = code === 'sold_out' && error instanceof ApiError && Array.isArray(error.body.menuItemIds) ? (error.body.menuItemIds as number[]) : []

  const canSend = lines.length > 0 && office !== null && menu.acceptingOrders
  const label = t(cart.editingOrderId !== null ? 'custSaveChanges' : 'custConfirm', { sum: money(subtotal + deliveryFee) })
  const native = useMainButton(canSend ? { text: label, onClick: send, loading: submit.isPending } : null)

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        if (canSend) send()
      }}
    >
      <Section title={t('custCartItems')}>
        <ul className="list">
          {lines.map((line) => {
            const item = menu.items.find((candidate) => candidate.id === line.menuItemId)!
            return (
              <li key={line.menuItemId}>
                <span>
                  {t('dishQty', { name: item.name, qty: String(line.qty) })}
                  {soldOutIds.includes(item.id) && <strong className="sold-out"> · {t('custSoldOutLine')}</strong>}
                </span>
                <span>{t('sum', { sum: money(line.qty * item.price) })}</span>
              </li>
            )
          })}
        </ul>
        <Button variant="link" onClick={() => navigation.back()}>
          {t('custChangeDishes')}
        </Button>
      </Section>
      <Section>
        <TextArea label={t('custComment')} value={cart.comment} onChange={(comment) => carts.set(menu.id, { ...cart, comment })} />
        <Select
          label={t('payment')}
          value={cart.paymentMethod}
          onChange={(event) => carts.set(menu.id, { ...cart, paymentMethod: event.target.value as PaymentMethod })}
          options={payments.map((value) => ({ value, label: t(`pay_${value}`) }))}
        />
      </Section>
      <Section title={t('office')}>
        {office && <p>{officeLabel(office.name, office.floorNote)}</p>}
        {launch.groupRef !== null && !changingOffice && (
          <Button variant="link" onClick={() => setChangingOffice(true)}>
            {t('custChangeOffice')}
          </Button>
        )}
        {changingOffice && <OfficePicker current={office} autoSelectSingle={false} onChosen={() => setChangingOffice(false)} />}
        {menu.progress?.bonuses.map((bonus) => (
          <p key={bonus.ruleId} className="bonus-line">
            {bonusLine(menu.progress!, bonus)}
          </p>
        ))}
      </Section>
      <Section>
        <p>{t('custSubtotal', { sum: money(subtotal) })}</p>
        <p>{t('custDeliveryFee', { sum: money(deliveryFee) })}</p>
        <p className="muted">{t('custBonusNote')}</p>
        <p>
          <strong>{t('totalSum', { sum: money(subtotal + deliveryFee) })}</strong>
        </p>
      </Section>
      {code !== 'already_ordered' && <CustomerError error={error} onRetry={error && !(error instanceof ApiError) ? send : undefined} />}
      {canSend && !native && (
        <Button variant="primary" type="submit" busy={submit.isPending}>
          {label}
        </Button>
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
