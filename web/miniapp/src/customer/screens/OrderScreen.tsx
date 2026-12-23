import { useQueryClient } from '@tanstack/react-query'
import { ApiError } from '../../api/client.ts'
import type { CustomerOrder, CustomerPlacedOrder } from '../../api/customerTypes.ts'
import type { OrderStatus } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { date, money, time } from '../../format.ts'
import { componentsText } from '../../ui/sets.ts'
import { t } from '../../i18n/index.ts'
import { addressDetails } from '../../ui/address.ts'
import { StatusPill } from '../../ui/display.tsx'
import { Icon } from '../../ui/Icon.tsx'
import { Button, Confirm, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { CardDetails } from '../../ui/PaymentCard.tsx'
import { customerKeys, useCustomerOrder, useMe } from '../queries.ts'
import { ReceiptSection } from '../ReceiptSection.tsx'
import { BonusNote, BonusTotals } from '../../ui/bonus.tsx'
import { countBonuses } from '../../ui/bonusText.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { CustomerError, LoadError } from '../ui.tsx'

const steps: OrderStatus[] = ['accepted', 'preparing', 'on_the_way', 'delivered']

/** qabul qilindi → tayyorlanmoqda → yo'lda → yetkazildi. */
function StatusSteps({ status }: { status: OrderStatus }) {
  if (status === 'cancelled') return <StatusPill tone="danger">{t('order_cancelled')}</StatusPill>
  const reached = steps.indexOf(status)
  return (
    <ol className="grid gap-2" aria-label={t('custOrderStatus')}>
      {steps.map((step, index) => (
        <li
          key={step}
          data-done={index <= reached}
          aria-current={index === reached ? 'step' : undefined}
          className="flex items-center gap-3 aria-[current=step]:font-bold"
        >
          <span className="sr-only">{t(index <= reached ? 'stepDone' : 'stepNotDone')}: </span>
          <span aria-hidden="true" className={`grid size-7 shrink-0 place-items-center rounded-full ${index <= reached ? 'bg-success text-tg-bg' : 'bg-tg-line'}`}>
            {index <= reached ? <Icon name="check" size={16} /> : <span className="text-xs">{index + 1}</span>}
          </span>
          {t(`order_${step}`)}
        </li>
      ))}
    </ol>
  )
}

function OrderBody({ order, notice }: { order: CustomerOrder; notice?: 'placed' }) {
  const { api, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const card = useMe().data?.cook.card ?? null
  const cancel = useSave(
    async () => {
      const placed = await api.post<CustomerPlacedOrder>(`/api/customer/orders/${order.id}/cancel`)
      client.setQueryData(customerKeys.order(order.id), placed.order)
    },
    [customerKeys.order(order.id), customerKeys.menus, customerKeys.orders, customerKeys.balance],
    undefined,
    { staleOn: ['deadline_passed', 'menu_not_open', 'order_not_editable', 'receipt_confirmed'] },
  )

  return (
    <>
      <Status text={notice === 'placed' ? t('custOrderPlaced') : null} />
      <Section>
        <p className="mb-3 text-sm text-tg-hint">{t('custOrderFor', { date: date(order.menuDate) })}</p>
        <StatusSteps status={order.status} />
      </Section>
      <Section title={t('custCartItems')}>
        <ul className="mb-3 divide-y divide-tg-line">
          {order.items.map((item) => (
            <li key={item.menuItemId} className="flex justify-between gap-3 py-2">
              <span className="min-w-0">
                {t('dishQty', { name: item.name, qty: String(item.qty) })}
                {item.kind === 'set' && item.components && item.components.length > 0 && (
                  <small className="block text-[13px] text-tg-hint">{t('custSetLine', { items: componentsText(item.components) })}</small>
                )}
                <BonusNote names={item.bonuses} />
              </span>
              <span className="shrink-0 font-semibold">{t('sum', { sum: money(item.lineTotal) })}</span>
            </li>
          ))}
        </ul>
        <BonusTotals counts={countBonuses(order.items)} />
        <p>{t('custSubtotal', { sum: money(order.subtotal) })}</p>
        {order.fulfillment === 'pickup' ? (
          <p>{t('custCartPickupFree')}</p>
        ) : order.fulfillment === 'taxi' && order.customerPaysDriver ? (
          <>
            <p>{t('custCartTaxi')}</p>
            <p className="text-[13px] text-tg-hint">{t('custCartTaxiNote')}</p>
          </>
        ) : (
          <p>{order.deliveryFee === 0 ? t('custCartDeliveryFree') : t('custDeliveryFee', { sum: money(order.deliveryFee) })}</p>
        )}
        {order.discount > 0 && <p className="text-success">{t('custDiscount', { sum: money(order.discount) })}</p>}
        <p className="mt-3 border-t border-tg-line pt-3 text-xl font-extrabold">{t('totalSum', { sum: money(order.total) })}</p>
      </Section>
      <Section>
        {order.fulfillment === 'pickup' ? (
          // Step 19: no address; the copy is the pickup place the cook named.
          <>
            <p className="text-sm text-tg-hint">{t('custPickupPlace')}</p>
            <p className="font-semibold">{order.address.name}</p>
            {order.readyAt && order.status !== 'delivered' && order.status !== 'cancelled' && (
              <p className="my-1">
                <StatusPill tone="success">{t('custPickupReady')}</StatusPill>
              </p>
            )}
          </>
        ) : (
          // The order's own copy: what the courier was told, even if the address changed since.
          <p>{t('custAddressLine', { address: order.address.name })}</p>
        )}
        {addressDetails(order.address) && <p className="text-sm text-tg-hint">{addressDetails(order.address)}</p>}
        {order.address.note && <p className="text-sm text-tg-hint">{order.address.note}</p>}
        <p>{t('custPaymentLine', { payment: t(`pay_${order.paymentMethod}`) })}</p>
        {order.comment && <p>{t('custCommentLine', { comment: order.comment })}</p>}
        {order.paidStatus === 'paid' && (
          <p className="mt-2">
            <StatusPill tone="success">{t('custPaid')}</StatusPill>
          </p>
        )}
        {/* Where to transfer, until the cook has the money; a waiting receipt shows the card it was sent for instead. */}
        {order.paymentMethod === 'card' && order.paidStatus !== 'paid' && order.status !== 'cancelled' && card && order.receipts?.[0]?.status !== 'pending' && (
          <CardDetails card={card} />
        )}
      </Section>
      <ReceiptSection order={order} />
      {order.editable && !preview && (
        <Section>
          <p className="mb-3 text-sm text-tg-hint">{t('custEditableUntil', { time: time(order.deadlineAt) })}</p>
          <div className="grid gap-2">
            <Button block onClick={() => navigation.push({ name: 'menu', menuId: order.menuId, editOrderId: order.id })}>
              {t('custEditOrder')}
            </Button>
            <Confirm label={t('cancelOrder')} confirmLabel={t('cancelOrderConfirm')} onConfirm={() => cancel.mutate(undefined)} busy={cancel.isPending} />
          </div>
        </Section>
      )}
      {/* A refusal stays when the buttons have gone (it says why); after an answer that never came the order itself tells. */}
      {(order.editable || cancel.error instanceof ApiError) && <CustomerError error={cancel.error} />}
    </>
  )
}

/** "Buyurtmam" (SPEC "Mijoz Mini App'i" 4): status, and changing or cancelling until the deadline. */
export function OrderScreen({ id, notice }: { id: number; notice?: 'placed' }) {
  const order = useCustomerOrder(id)
  return (
    <Screen title={t('orderTitle', { id: String(id) })}>
      {order.isPending && <Loading />}
      <LoadError query={order} />
      {order.data && <OrderBody order={order.data} notice={notice} />}
    </Screen>
  )
}
