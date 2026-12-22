import { useEffect, useState } from 'react'
import { ApiError, refusedWith } from '../../api/client.ts'
import type { Customer, Menu, Order, PaymentMethod, PersonalAddress, PlacedOrder } from '../../api/types.ts'
import { money } from '../../format.ts'
import { componentsText } from '../../ui/sets.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Alert, SaveBar, Button, Confirm, ErrorText, Field, FieldRow, Loading, Screen, Section, Segmented, Select, Status, TextArea } from '../../ui/ui.tsx'
import { placeName } from '../../ui/address.ts'
import { toNumber } from '../../ui/helpers.ts'
import { CookBonusLine } from '../../ui/bonus.tsx'
import { countBonuses } from '../../ui/bonusText.ts'
import { rowGap } from '../../ui/tokens.ts'
import { useImpersonation } from '../impersonation.ts'
import { keys, useAddresses, useCustomerAddresses, useCustomers, useDeliveryTerms, useMenu, useMenuOrders, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const payments: PaymentMethod[] = ['cash', 'card']

/** Adds a phone customer (name and phone) without leaving the order form. */
function NewCustomer({ onAdded }: { onAdded: (customer: Customer) => void }) {
  const api = useApi()
  const [open, setOpen] = useState(false)
  const [name, setName] = useState('')
  const [phone, setPhone] = useState('')
  const add = useSave(
    () => api.post<Customer>('/api/cook/customers', { name, phone, addressId: null }),
    [keys.customers],
    (customer) => {
      setOpen(false)
      onAdded(customer)
    },
    { done: 'customerAdded' },
  )

  if (!open) return <Button variant="link" onClick={() => setOpen(true)}>{t('newCustomer')}</Button>
  return (
    <Section>
      <Field label={t('firstName')} value={name} onChange={(event) => setName(event.target.value)} autoComplete="off" />
      <Field label={t('phone')} type="tel" inputMode="tel" value={phone} onChange={(event) => setPhone(event.target.value)} />
      <ErrorText error={add.error} />
      <Button onClick={() => add.mutate(undefined)} busy={add.isPending} disabled={!name.trim() || !phone.trim()}>
        {t('addCustomer')}
      </Button>
    </Section>
  )
}

const optional = (value: string) => value.trim() || null

/**
 * A phone customer's personal address, typed by the cook (Q3): the text is required, the map point is not — such an
 * address is only listed, never on a map. A Telegram customer adds their own (plan decision 6).
 */
function NewCustomerAddress({ customerId, onAdded }: { customerId: number; onAdded: (address: PersonalAddress) => void }) {
  const api = useApi()
  const [open, setOpen] = useState(false)
  const [values, setValues] = useState({ name: '', addressText: '', entrance: '', floor: '', apartment: '', landmark: '', note: '' })
  const set = (field: keyof typeof values) => (event: { target: { value: string } }) => setValues({ ...values, [field]: event.target.value })
  const add = useSave(
    () =>
      api.post<PersonalAddress>(`/api/cook/customers/${customerId}/addresses`, {
        name: values.name.trim(),
        lat: null,
        lng: null,
        addressText: optional(values.addressText),
        entrance: optional(values.entrance),
        floor: optional(values.floor),
        apartment: optional(values.apartment),
        landmark: optional(values.landmark),
        note: optional(values.note),
      }),
    [['customer-addresses', customerId], keys.customers],
    (address) => {
      setOpen(false)
      setValues({ name: '', addressText: '', entrance: '', floor: '', apartment: '', landmark: '', note: '' })
      onAdded(address)
    },
    { done: 'addressSaved' },
  )

  if (!open) return <Button variant="link" onClick={() => setOpen(true)}>{t('cookAddCustomerAddress')}</Button>
  return (
    <div className="mt-2 rounded-control border border-tg-line p-3">
      <p className="mb-2 text-[13px] text-tg-hint">{t('cookCustomerAddressHint')}</p>
      <Field label={t('name')} value={values.name} onChange={set('name')} maxLength={100} autoComplete="off" />
      <Field label={t('addressText')} value={values.addressText} onChange={set('addressText')} autoComplete="off" />
      <FieldRow columns={3}>
        <Field label={t('entrance')} value={values.entrance} onChange={set('entrance')} />
        <Field label={t('floor')} value={values.floor} onChange={set('floor')} />
        <Field label={t('apartment')} value={values.apartment} onChange={set('apartment')} />
      </FieldRow>
      <Field label={t('landmark')} value={values.landmark} onChange={set('landmark')} />
      <Field label={t('addressNote')} value={values.note} onChange={set('note')} />
      <ErrorText error={add.error} />
      <Button onClick={() => add.mutate(undefined)} busy={add.isPending} disabled={!values.name.trim() || !values.addressText.trim()}>
        {t('custSaveAddress')}
      </Button>
    </div>
  )
}

type OrderFormProps = {
  menu: Menu
  customers: Customer[]
  order?: Order
  notice?: 'already_ordered' | 'order_changed'
  /** The server refused the edit because the order is another one by now (409 `order_changed`). */
  onOrderChanged: () => Promise<void>
}

function OrderForm({ menu, customers, order, notice, onOrderChanged }: OrderFormProps) {
  const api = useApi()
  const navigation = useNavigation()
  const addresses = useAddresses()
  // An admin acting as the cook never sees a personal address, so does not write one either (403 impersonation_not_allowed).
  const impersonating = useImpersonation() !== null
  const [requestId, setRequestId] = useState(() => globalThis.crypto.randomUUID())
  // What the form was filled from: the order is polled while the cook types, and a newer version is not what they edit.
  const [version] = useState(order?.version)
  const [added, setAdded] = useState<Customer[]>([])
  const all = [...customers, ...added.filter((extra) => !customers.some((customer) => customer.id === extra.id))]
  const [customerId, setCustomerId] = useState(order ? String(order.customerId) : '')
  const [addressId, setAddressId] = useState(order?.addressId != null ? String(order.addressId) : '')
  const terms = useDeliveryTerms()
  // Step 19: the customer picks the order up (no address), when the cook offers pickup or the order is one already.
  const [pickup, setPickup] = useState(order?.fulfillment === 'pickup')
  const [manualFee, setManualFee] = useState(order && order.fulfillment !== 'pickup' ? String(order.deliveryFee) : '')
  // Sets and dishes on sale (step 17): a hidden pool row is never sold alone, unless an old order already has it.
  const sellable = menu.items.filter((item) => item.kind === 'set' || item.listed || order?.items.some((line) => line.menuItemId === item.id))
  const [qty, setQty] = useState<Record<number, string>>(() =>
    Object.fromEntries(sellable.map((item) => [item.id, String(order?.items.find((line) => line.menuItemId === item.id)?.qty ?? 0)])),
  )
  const [payment, setPayment] = useState<PaymentMethod>(order?.paymentMethod ?? 'cash')
  const [comment, setComment] = useState(order?.comment ?? '')
  // Nothing to save or cancel: a cancelled order, or one the server no longer changes (delivered, or its menu ended long ago).
  const cancelled = order?.status === 'cancelled'
  const locked = cancelled || order?.canChange === false
  const warning = locked && !cancelled ? t('code_order_not_editable') : notice === 'already_ordered' ? t('alreadyOrdered') : null

  const customer = all.find((candidate) => String(candidate.id) === customerId) ?? null
  const personal = useCustomerAddresses(order ? order.customerId : (customer?.id ?? null))

  const chooseCustomer = (id: string) => {
    setCustomerId(id)
    const address = all.find((customer) => String(customer.id) === id)?.addressId
    if (address) setAddressId(String(address))
  }

  const items = sellable
    .map((item) => ({ menuItemId: item.id, qty: toNumber(qty[item.id] ?? '0') ?? 0 }))
    .filter((line) => line.qty > 0)
  // Distance terms and an address without a map point (a phone customer's, typed by the cook): the cook types the fee.
  const chosenPoint = [...(personal.data ?? []), ...(addresses.data ?? [])].find((address) => String(address.id) === addressId)
  const needsFee = !pickup && terms.data?.mode === 'distance' && chosenPoint !== undefined && (chosenPoint.lat == null || chosenPoint.lng == null)
  const pickupOffered = terms.data?.pickup.enabled === true || order?.fulfillment === 'pickup'
  const fields = {
    addressId: !pickup && addressId ? Number(addressId) : null,
    items,
    paymentMethod: payment,
    comment: comment.trim() || null,
    fulfillment: pickup ? ('pickup' as const) : ('delivery' as const),
    deliveryFee: needsFee ? toNumber(manualFee) : null,
  }

  const save = useSave(
    () =>
      order
        ? api.put<PlacedOrder>(`/api/cook/orders/${order.id}`, { ...fields, expectedVersion: version })
        : api.post<PlacedOrder>(`/api/cook/menus/${menu.id}/orders`, { clientRequestId: requestId, cookCustomerId: Number(customerId), ...fields }),
    [keys.orders(menu.id), keys.today, keys.menu(menu.id), keys.customerDebts],
    () => navigation.back(),
    {
      done: 'saved',
      failed: async (failure) => {
        // The id belongs to an order cancelled since: the next try is a new request.
        if (refusedWith(failure, 'request_id_in_use')) setRequestId(globalThis.crypto.randomUUID())
        if (refusedWith(failure, 'order_changed')) await onOrderChanged()
      },
    },
  )
  const cancel = useSave(() => api.post<PlacedOrder>(`/api/cook/orders/${order!.id}/cancel`), [keys.orders(menu.id), keys.today, keys.menu(menu.id)], () => navigation.back())

  // A second order for the same customer: open the existing one instead (SPEC "Mijoz Mini App'i" → "Qoidalar").
  const error = save.error
  const existing = error instanceof ApiError && error.code === 'already_ordered' && typeof error.body.existingOrderId === 'number'
    ? error.body.existingOrderId
    : null
  useEffect(() => {
    if (existing !== null) navigation.replace({ name: 'order-edit', menuId: menu.id, orderId: existing, notice: 'already_ordered' })
  }, [existing, menu.id, navigation])

  // After the close (step 10): the address is fixed (the route is planned), the difference changes what is unpaid.
  const afterClose = order !== undefined && (menu.status === 'closed' || menu.status === 'delivered')
  const total = items.reduce((sum, line) => sum + line.qty * (menu.items.find((item) => item.id === line.menuItemId)?.price ?? 0), 0)
  // Cook bonuses: a line the order had keeps its copy; a new line takes the menu row's bonuses (as the server does).
  const bonusCounts = countBonuses(items.map((line) => ({
    qty: line.qty,
    bonuses: order?.items.find((old) => old.menuItemId === line.menuItemId)?.bonuses
      ?? menu.items.find((item) => item.id === line.menuItemId)?.bonuses?.map((bonus) => bonus.name),
  })))
  // As the server sets it after the close: the delivery fee stays, the discount never grows.
  const newTotal = afterClose ? total + order.deliveryFee - Math.min(order.discount, total + order.deliveryFee) : 0
  const delta = afterClose ? newTotal - order.total : 0
  // No customer credit (owner, 2026-12-05): what was paid over the new total, or all of it on a cancel, goes back.
  const refundOnSave = afterClose ? Math.max(0, order.paid - newTotal) : 0
  // Before the close a card receipt the cook confirmed is not in the ledger yet, but a cancel gives it back too (step 16).
  const refundOnCancel = afterClose ? order.paid : (order?.receiptPaid ?? 0)
  const [askRefund, setAskRefund] = useState(false)
  const asking = askRefund && refundOnSave > 0
  const submit = () => (refundOnSave > 0 && !asking ? setAskRefund(true) : save.mutate(undefined))
  const native = useMainButton(locked || asking ? null : { text: t('saveOrder'), onClick: submit, loading: save.isPending })

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        if (!locked) submit()
      }}
    >
      <Status text={warning} />
      <Section>
        {order ? (
          <p>
            <strong>{order.customerName}</strong> {order.customerPhone && <span className="text-tg-hint">{order.customerPhone}</span>}
          </p>
        ) : (
          <>
            <Select
              label={t('customer')}
              value={customerId}
              onChange={(event) => chooseCustomer(event.target.value)}
              options={[{ value: '', label: t('chooseCustomer') }, ...all.map((customer) => ({ value: String(customer.id), label: customer.phone ? `${customer.firstName} · ${customer.phone}` : customer.firstName }))]}
            />
            <NewCustomer
              onAdded={(customer) => {
                setAdded((current) => [...current, customer])
                setCustomerId(String(customer.id))
              }}
            />
          </>
        )}
        {pickupOffered && !afterClose && (
          <Segmented
            label={t('orderFormFulfillment')}
            value={pickup ? 'pickup' : 'delivery'}
            onChange={(picked) => setPickup(picked === 'pickup')}
            options={[
              { value: 'delivery', label: t('custFulfillDelivery') },
              { value: 'pickup', label: t('custFulfillPickup') },
            ]}
          />
        )}
        {pickup ? (
          <p className="mb-2 font-semibold">{t('orderPickup')}{terms.data?.pickup.text ? ` · ${terms.data.pickup.text}` : ''}</p>
        ) : (
          <Select
            label={t('addressLabel')}
            value={addressId}
            onChange={(event) => setAddressId(event.target.value)}
            disabled={afterClose}
            options={[
              { value: '', label: t('customerAddress') },
              ...(personal.data ?? []).map((address) => ({
                value: String(address.id),
                label: address.addressText ? `${placeName(address)} · ${address.addressText}` : placeName(address),
              })),
              ...(addresses.data ?? []).map((address) => ({ value: String(address.id), label: address.name })),
            ]}
          />
        )}
        {needsFee && !afterClose && (
          <Field label={t('orderFormManualFee')} inputMode="numeric" hint={t('orderFormManualFeeHint')} value={manualFee} onChange={(event) => setManualFee(event.target.value)} />
        )}
        {afterClose && !locked && <p className="mb-2 text-[13px] text-tg-hint">{t('orderClosedEditHint')}</p>}
        <ErrorText error={personal.error} />
        {!afterClose && !pickup && !impersonating && customer?.managedByCook && <NewCustomerAddress customerId={customer.id} onAdded={(address) => setAddressId(String(address.id))} />}
      </Section>
      <Section title={t('menuDishes')}>
        {sellable.map((item) => (
          <Field
            key={item.id}
            label={t('qtyLabel', { name: item.name })}
            inputMode="numeric"
            hint={`${item.kind === 'set' ? `${componentsText(item.components)} · ` : ''}${money(item.price)}${item.soldOut ? ` · ${t('status_closed')}` : ''}`}
            value={qty[item.id] ?? '0'}
            onChange={(event) => setQty((current) => ({ ...current, [item.id]: event.target.value }))}
          />
        ))}
        <CookBonusLine total counts={bonusCounts} />
        <p className="mt-1 border-t border-tg-line pt-3 text-xl font-extrabold">{t('totalSum', { sum: money(total) })}</p>
        {afterClose && delta !== 0 && (
          <p className="mt-1 font-semibold">{t('orderDebtDelta', { amount: `${delta > 0 ? '+' : '−'}${money(Math.abs(delta))}` })}</p>
        )}
      </Section>
      <Section>
        <Select
          label={t('payment')}
          value={payment}
          onChange={(event) => setPayment(event.target.value as PaymentMethod)}
          options={payments.map((value) => ({ value, label: t(`pay_${value}`) }))}
        />
        <TextArea label={t('comment')} value={comment} onChange={setComment} />
      </Section>
      {!(error instanceof ApiError && error.code === 'already_ordered') && <ErrorText error={error} />}
      {notice === 'order_changed' && !error && <Alert text={t('code_order_changed')} />}
      {asking && (
        <div className="mb-3 grid gap-2 rounded-control bg-tg-button/10 p-3" role="group" aria-label={t('saveOrder')}>
          <p className="text-sm">{t('refundNotice', { amount: money(refundOnSave) })}</p>
          <div className={`grid grid-cols-2 ${rowGap}`}>
            <Button variant="primary" onClick={() => save.mutate(undefined)} busy={save.isPending}>
              {t('saveRefundConfirm')}
            </Button>
            <Button onClick={() => setAskRefund(false)}>{t('cancel')}</Button>
          </div>
        </div>
      )}
      {!native && !asking && !locked && (
        <SaveBar busy={save.isPending}>{t('saveOrder')}</SaveBar>
      )}
      {order && !locked && (
        <Section>
          <Confirm
            label={t('cancelOrder')}
            confirmLabel={t('cancelOrderConfirm')}
            hint={refundOnCancel > 0 ? t('refundNotice', { amount: money(refundOnCancel) }) : undefined}
            onConfirm={() => cancel.mutate(undefined)}
            busy={cancel.isPending}
          />
          <ErrorText error={cancel.error} />
        </Section>
      )}
    </form>
  )
}

/** A phone order on a customer's behalf: new, or an existing one to change or cancel (until the deadline). */
export function OrderFormScreen({ menuId, orderId, notice }: { menuId: number; orderId?: number; notice?: 'already_ordered' }) {
  const menu = useMenu(menuId)
  const customers = useCustomers()
  const orders = useMenuOrders(orderId === undefined ? undefined : menuId)
  const order = orders.data?.orders.find((candidate) => candidate.id === orderId)
  const ready = menu.data && customers.data && (orderId === undefined || order)
  // An edit of an order somebody else changed meanwhile (or whose menu closed): the form starts again from what it is now.
  const [restarts, setRestarts] = useState(0)
  const restart = async () => {
    const loaded = await Promise.all([menu.refetch(), orders.refetch()])
    if (loaded.every((query) => query.isSuccess)) setRestarts((count) => count + 1)
  }

  return (
    <Screen title={orderId === undefined ? t('newOrderTitle') : t('orderTitle', { id: String(orderId) })}>
      {!ready && <Loading />}
      <ErrorText error={menu.error ?? customers.error ?? orders.error} />
      {ready && (
        <OrderForm
          key={`${orderId ?? 'new'}-${restarts}`}
          menu={menu.data!}
          customers={customers.data!}
          order={order}
          notice={restarts > 0 ? 'order_changed' : notice}
          onOrderChanged={restart}
        />
      )}
    </Screen>
  )
}
