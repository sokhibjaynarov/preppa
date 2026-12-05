import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { ApiError } from '../../api/client.ts'
import type { CustomerMenu, CustomerMe, CustomerPlacedOrder } from '../../api/customerTypes.ts'
import type { PaymentMethod } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Progress } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { List, Row } from '../../ui/list.tsx'
import { Button, Loading, Screen, Section, Segmented, TextArea } from '../../ui/ui.tsx'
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
    } else if (code === 'profile_required' || code === 'address_required') {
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
      <h2 className="sr-only">{t('custCartItems')}</h2>
      <List>
        {lines.map((line) => {
          const item = menu.items.find((candidate) => candidate.id === line.menuItemId)!
          return (
            <Row key={line.menuItemId}>
              <div className="flex items-center gap-3">
                <span className="min-w-0 flex-1">
                  <b className="block">{item.name}</b>
                  <span className="text-[13px] text-tg-hint">
                    {t('sum', { sum: money(item.price) })} × {line.qty}
                  </span>
                  {soldOutIds.includes(item.id) && <strong className="block text-sm text-tg-danger">{t('custSoldOutLine')}</strong>}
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
          value={cart.paymentMethod}
          onChange={(paymentMethod: PaymentMethod) => carts.set(menu.id, { ...cart, paymentMethod })}
          options={payments.map((value) => ({ value, label: t(`pay_${value}`) }))}
        />
      </Section>
      <Section title={t('office')}>
        {office && <p className="mb-2 font-semibold">{officeLabel(office.name, office.floorNote)}</p>}
        {menu.progress?.bonuses.map((bonus) => (
          <div key={bonus.ruleId} className="mb-2">
            <Progress value={menu.progress!.orders} max={bonus.threshold} label={officeLabel(menu.progress!.name, menu.progress!.floorNote)}>
              {bonusLine(menu.progress!, bonus)}
            </Progress>
          </div>
        ))}
        {launch.groupRef !== null && !changingOffice && (
          <Button variant="link" onClick={() => setChangingOffice(true)}>
            {t('custChangeOffice')}
          </Button>
        )}
        {changingOffice && <OfficePicker current={office} autoSelectSingle={false} onChosen={() => setChangingOffice(false)} />}
      </Section>
      <Section>
        <p>{t('custSubtotal', { sum: money(subtotal) })}</p>
        <p>{t('custDeliveryFee', { sum: money(deliveryFee) })}</p>
        <p className="mt-1 text-[13px] text-tg-hint">{t('custBonusNote')}</p>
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
