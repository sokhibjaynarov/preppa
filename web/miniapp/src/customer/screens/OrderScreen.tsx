import { useQueryClient } from '@tanstack/react-query'
import type { CustomerOrder, CustomerPlacedOrder } from '../../api/customerTypes.ts'
import type { OrderStatus } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Button, Confirm, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { customerKeys, useCustomerOrder } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { CustomerError } from '../ui.tsx'

const steps: OrderStatus[] = ['accepted', 'preparing', 'on_the_way', 'delivered']

/** qabul qilindi → tayyorlanmoqda → yo'lda → yetkazildi. */
function StatusSteps({ status }: { status: OrderStatus }) {
  if (status === 'cancelled') return <p className="order-cancelled">{t('order_cancelled')}</p>
  const reached = steps.indexOf(status)
  return (
    <ol className="steps" aria-label={t('custOrderStatus')}>
      {steps.map((step, index) => (
        <li key={step} data-done={index <= reached} aria-current={index === reached ? 'step' : undefined}>
          {t(`order_${step}`)}
        </li>
      ))}
    </ol>
  )
}

function OrderBody({ order, notice }: { order: CustomerOrder; notice?: 'placed' | 'credit_limit' }) {
  const { api, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const cancel = useSave(
    () => api.post<CustomerPlacedOrder>(`/api/customer/orders/${order.id}/cancel`),
    [customerKeys.menus, customerKeys.orders, customerKeys.balance],
    (placed) => client.setQueryData(customerKeys.order(order.id), placed.order),
  )

  return (
    <>
      <Status text={notice === 'placed' ? t('custOrderPlaced') : notice === 'credit_limit' ? t('custCreditWarning') : null} />
      <Section>
        <p>{t('custOrderFor', { date: date(order.menuDate) })}</p>
        <StatusSteps status={order.status} />
      </Section>
      <Section title={t('custCartItems')}>
        <ul className="list">
          {order.items.map((item) => (
            <li key={item.menuItemId}>
              <span>{t('dishQty', { name: item.name, qty: String(item.qty) })}</span>
              <span>{t('sum', { sum: money(item.lineTotal) })}</span>
            </li>
          ))}
        </ul>
        <p>{t('custSubtotal', { sum: money(order.subtotal) })}</p>
        <p>{t('custDeliveryFee', { sum: money(order.deliveryFee) })}</p>
        {order.discount > 0 && <p>{t('custDiscount', { sum: money(order.discount) })}</p>}
        <p>
          <strong>{t('totalSum', { sum: money(order.total) })}</strong>
        </p>
      </Section>
      <Section>
        <p>{t('custOfficeLine', { office: order.officeName })}</p>
        <p>{t('custPaymentLine', { payment: t(`pay_${order.paymentMethod}`) })}</p>
        {order.comment && <p>{t('custCommentLine', { comment: order.comment })}</p>}
        {order.paidStatus === 'paid' && <p>{t('custPaid')}</p>}
      </Section>
      {order.editable && !preview && (
        <Section>
          <p className="muted">{t('custEditableUntil', { time: time(order.deadlineAt) })}</p>
          <Button onClick={() => navigation.push({ name: 'menu', menuId: order.menuId, editOrderId: order.id })}>{t('custEditOrder')}</Button>
          <Confirm label={t('cancelOrder')} confirmLabel={t('cancelOrderConfirm')} onConfirm={() => cancel.mutate(undefined)} busy={cancel.isPending} />
          <CustomerError error={cancel.error} />
        </Section>
      )}
    </>
  )
}

/** "Buyurtmam" (SPEC "Mijoz Mini App'i" 4): status, and changing or cancelling until the deadline. */
export function OrderScreen({ id, notice }: { id: number; notice?: 'placed' | 'credit_limit' }) {
  const order = useCustomerOrder(id)
  return (
    <Screen title={t('orderTitle', { id: String(id) })}>
      {order.isPending && <Loading />}
      <CustomerError error={order.error} onRetry={() => void order.refetch()} />
      {order.data && <OrderBody order={order.data} notice={notice} />}
    </Screen>
  )
}
