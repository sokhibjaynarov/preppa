import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import type { KeyboardEvent, ReactNode, Ref } from 'react'
import { ApiError, refusedWith } from '../../api/client.ts'
import type * as Api from '../../api/contract.generated.ts'
import type { Address, Customer, DeliveryTerms, Menu, MenuOrders, Order, PaymentMethod, PersonalAddress, PlacedOrder } from '../../api/types.ts'
import { isPriced, km as kmText } from '../../delivery/terms.ts'
import type { DeliveryQuote } from '../../delivery/terms.ts'
import { money } from '../../format.ts'
import { componentsText } from '../../ui/sets.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Alert, SaveBar, Button, Confirm, ErrorText, Field, FieldProblem, FieldRow, LoadError, Loading, Question, Screen, Section, Segmented, Select, Status, TextArea } from '../../ui/ui.tsx'
import { placeName } from '../../ui/address.ts'
import { numberProblem, textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useSwapFocus } from '../../ui/focus.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { readFailed, toNumber } from '../../ui/helpers.ts'
import { CookBonusLine } from '../../ui/bonus.tsx'
import { countBonuses } from '../../ui/bonusText.ts'
import { useImpersonation } from '../impersonation.ts'
import { limits } from '../limits.ts'
import { orderDelivery, orderKm, typesFee } from '../orderDelivery.ts'
import { keys, useAddresses, useCustomerAddresses, useCustomers, useDeliveryTerms, useMenu, useMenuOrders, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const payments: PaymentMethod[] = ['cash', 'card']

/** A link that opens a small form in its own place, with the focus in its first field; done, the link is back. */
function OpensForm({ label, onOpen, children }: {
  label: string
  onOpen?: () => void
  children: (first: Ref<HTMLInputElement>, close: () => void) => ReactNode
}) {
  const [open, setOpen] = useState(false)
  const { opener, inside } = useSwapFocus<HTMLInputElement>(open)
  if (open) return children(inside, () => setOpen(false))
  return (
    <Button
      ref={opener}
      variant="link"
      onClick={() => {
        setOpen(true)
        onOpen?.()
      }}
    >
      {label}
    </Button>
  )
}

/** The small forms sit inside the order's form: Enter in their fields is their own button, not "save the order". */
const enterIs = (submit: () => void) => (event: KeyboardEvent<HTMLElement>) => {
  if (event.key !== 'Enter' || !(event.target instanceof HTMLInputElement)) return
  event.preventDefault()
  submit()
}

/**
 * Adds a phone customer (name and phone) without leaving the order form. A phone the cook already has belongs to one of
 * their customers: the server names them, and the order is theirs (`existed`).
 */
function NewCustomer({ first, onChosen }: { first: Ref<HTMLInputElement>; onChosen: (customer: Customer, existed: boolean) => void }) {
  const api = useApi()
  const client = useQueryClient()
  const [name, setName] = useState('')
  const [phone, setPhone] = useState('')
  const add = useSave(
    () => api.post<Customer>('/api/cook/customers', { name, phone, addressId: null } satisfies Api.PhoneCustomerRequest),
    [keys.customers],
    (customer) => onChosen(customer, false),
    {
      done: 'customerAdded',
      staleOn: ['customer_exists'],
      failed: async (failure) => {
        if (!refusedWith(failure, 'customer_exists')) return
        // In the list by now, or past its end (the list is capped).
        const id = failure.body.existingCustomerId
        const existing = client.getQueryData<Customer[]>(keys.customers)?.find((customer) => customer.id === id)
          ?? (await api.get<Customer>(`/api/cook/customers/${id}`).catch(() => null))
        if (existing) onChosen(existing, true)
      },
    },
  )
  const check = useFormCheck<HTMLDivElement>({ name: textProblem(name), phone: textProblem(phone) }, add.error)
  const refused = fieldRefusal(add.error, { name: t('fieldLength', { max: '100' }) })
  const submit = check.checked(() => add.mutate(undefined))

  return (
    <div ref={check.form} onKeyDown={enterIs(submit)}>
      <Section>
        <Field ref={first} label={t('firstName')} value={name} onChange={(event) => setName(event.target.value)} autoComplete="off" error={check.problem('name') ?? refused('name')} />
        <Field label={t('phone')} type="tel" inputMode="tel" value={phone} onChange={(event) => setPhone(event.target.value)} error={check.problem('phone') ?? refused('phone')} />
        <ErrorText error={add.error} />
        <Button onClick={submit} busy={add.isPending}>
          {t('addCustomer')}
        </Button>
      </Section>
    </div>
  )
}

const optional = (value: string) => value.trim() || null

/**
 * A phone customer's personal address, typed by the cook (Q3): the text is required, the map point is not — such an
 * address is only listed, never on a map. A Telegram customer adds their own (plan decision 6).
 */
function NewCustomerAddress({ first, customerId, onAdded }: { first: Ref<HTMLInputElement>; customerId: number; onAdded: (address: PersonalAddress) => void }) {
  const api = useApi()
  const client = useQueryClient()
  // Made once per form: "Saqlash" pressed again after a lost answer changes the address it made, not a second one.
  const [requestId] = useState(() => globalThis.crypto.randomUUID())
  const [values, setValues] = useState({ name: '', addressText: '', entrance: '', floor: '', apartment: '', landmark: '', note: '' })
  const post = async () => {
    const added = await api.post<PersonalAddress>(`/api/cook/customers/${customerId}/addresses`, {
      clientRequestId: requestId,
      name: values.name.trim(),
      lat: null,
      lng: null,
      addressText: optional(values.addressText),
      entrance: optional(values.entrance),
      floor: optional(values.floor),
      apartment: optional(values.apartment),
      landmark: optional(values.landmark),
      note: optional(values.note),
    } satisfies Api.PhoneCustomerAddressRequest)
    // In the list at once, not after the reload: the order's address is chosen from it. A first try's may be there already.
    client.setQueryData<PersonalAddress[]>(['customer-addresses', customerId], (known) => known && [...known.filter((other) => other.id !== added.id), added])
    return added
  }
  const add = useSave(post, [['customer-addresses', customerId], keys.customers], onAdded, { done: 'addressSaved' })
  const check = useFormCheck<HTMLDivElement>({ name: textProblem(values.name), addressText: textProblem(values.addressText) }, add.error)
  const refused = fieldRefusal(add.error, { name: t('fieldLength', { max: '100' }) })
  const submit = check.checked(() => add.mutate(undefined))
  const field = (name: keyof typeof values) => ({
    value: values[name],
    onChange: (event: { target: { value: string } }) => setValues({ ...values, [name]: event.target.value }),
    error: check.problem(name) ?? refused(name),
  })

  return (
    <div ref={check.form} className="mt-2 rounded-control border border-tg-line p-3" onKeyDown={enterIs(submit)}>
      <p className="mb-2 text-[13px] text-tg-hint">{t('cookCustomerAddressHint')}</p>
      <Field ref={first} label={t('name')} {...field('name')} maxLength={100} autoComplete="off" />
      <Field label={t('addressText')} {...field('addressText')} autoComplete="off" />
      <FieldRow columns={3}>
        <Field label={t('entrance')} {...field('entrance')} />
        <Field label={t('floor')} {...field('floor')} />
        <Field label={t('apartment')} {...field('apartment')} />
      </FieldRow>
      <Field label={t('landmark')} {...field('landmark')} />
      <Field label={t('addressNote')} {...field('note')} />
      <ErrorText error={add.error} />
      <Button onClick={submit} busy={add.isPending}>
        {t('custSaveAddress')}
      </Button>
    </div>
  )
}

/** The delivery on its own line, as in the customer's cart; one that cannot be counted (yet) says so, and has no total. */
function DeliveryLine({ delivery, byDistance }: { delivery: DeliveryQuote | null; byDistance: boolean }) {
  if (delivery?.taxi) {
    return (
      <>
        <p>{t('orderTaxi')}</p>
        <p className="text-[13px]">{t(delivery.customerPaysDriver ? 'orderTaxiCustomerPays' : 'orderTaxiCookPays')}</p>
      </>
    )
  }
  switch (delivery?.kind) {
    case 'pickup':
      return <p>{t('custCartPickupFree')}</p>
    case 'free':
      return <p className="font-semibold text-success">{t('custCartDeliveryFree')}</p>
    case 'fee':
      return (
        <p>
          {byDistance && delivery.distanceKm !== null
            ? t('custCartDeliveryKm', { km: kmText(delivery.distanceKm, true), sum: t('sum', { sum: money(delivery.fee) }) })
            : t('custDeliveryFee', { sum: money(delivery.fee) })}
        </p>
      )
    case 'outside':
      return <p className="font-semibold text-tg-danger-ink">{t('code_outside_radius')}</p>
    case 'pickup_unavailable':
      return <p className="font-semibold text-tg-danger-ink">{t('code_pickup_unavailable')}</p>
    default:
      return <p>{t('orderFeeUnknown')}</p>
  }
}

type OrderFormProps = {
  menu: Menu
  customers: Customer[]
  terms: DeliveryTerms
  /** The cook's active shared addresses. */
  addresses: Address[]
  order?: Order
  notice?: 'already_ordered' | 'order_changed'
  /** The server refused the edit because the order is another one by now (409 `order_changed`). */
  onOrderChanged: () => Promise<void>
}

function OrderForm({ menu, customers, terms, addresses, order, notice, onOrderChanged }: OrderFormProps) {
  const api = useApi()
  const client = useQueryClient()
  const navigation = useNavigation()
  // An admin acting as the cook never sees a personal address, so does not write one either (403 impersonation_not_allowed).
  const impersonating = useImpersonation() !== null
  const [requestId, setRequestId] = useState(() => globalThis.crypto.randomUUID())
  // What the form was filled from: the order is polled while the cook types, and a newer version is not what they edit.
  const [version] = useState(order?.version)
  const [added, setAdded] = useState<Customer[]>([])
  const all = [...customers, ...added.filter((extra) => !customers.some((customer) => customer.id === extra.id))]
  const [customerId, setCustomerId] = useState(order ? String(order.customerId) : '')
  /** Chosen because the phone of a "new" customer turned out to be theirs. */
  const [byPhone, setByPhone] = useState(false)
  const [addressId, setAddressId] = useState(order?.addressId != null ? String(order.addressId) : '')
  // Step 19: the customer picks the order up (no address), when the cook offers pickup or the order is one already.
  const [pickup, setPickup] = useState(order?.fulfillment === 'pickup')
  // A typed fee is the fee to one address: the edited order's own has the order's, with any other it is typed anew.
  const feeTo = (address: string) => (order?.addressId != null && address === String(order.addressId) ? String(order.deliveryFee) : '')
  const [manualFee, setManualFee] = useState(feeTo(addressId))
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
  const warning = cancelled ? t('code_order_cancelled') : locked ? t('code_order_not_editable') : notice === 'already_ordered' ? t('alreadyOrdered') : null

  const customer = all.find((candidate) => String(candidate.id) === customerId) ?? null
  const personal = useCustomerAddresses(order ? order.customerId : (customer?.id ?? null))

  const chooseAddress = (id: string) => {
    setAddressId(id)
    setManualFee(feeTo(id))
  }
  /** Another customer lives elsewhere: their usual address, or none, never the one of the customer before. */
  const chooseCustomer = (chosen: Customer | undefined, existed = false) => {
    setCustomerId(chosen ? String(chosen.id) : '')
    setByPhone(existed)
    chooseAddress(chosen?.addressId != null ? String(chosen.addressId) : '')
  }

  const items = sellable
    .map((item) => ({ menuItemId: item.id, qty: toNumber(qty[item.id] ?? '0') ?? 0 }))
    .filter((line) => line.qty > 0)
  const pickupOffered = terms.pickup.enabled || order?.fulfillment === 'pickup'

  // After the close (step 10): the address is fixed (the route is planned), the difference changes what is unpaid.
  const afterClose = order !== undefined && (menu.status === 'closed' || menu.status === 'delivered')
  const subtotal = items.reduce((sum, line) => sum + line.qty * (menu.items.find((item) => item.id === line.menuItemId)?.price ?? 0), 0)
  // Where the order goes. Nothing chosen on a new one is the customer's usual address; an edited order goes by its own copy
  // of the address, which may have been changed or put away since.
  const places = [...(personal.data ?? []), ...addresses]
  const own = order?.addressId ?? null
  // A shared address the cook has put away stays the customer's usual one on the server: found in no list, it is none.
  const inUse = (id: number | null) => id !== null && (id === own || personal.data === undefined || places.some((address) => address.id === id))
  const usual = !order && customer && inUse(customer.addressId) ? customer.addressId : null
  const wanted = addressId ? Number(addressId) : usual
  const target = !pickup && inUse(wanted) ? wanted : null
  const place = target === null ? null : target === own ? order!.address : (places.find((address) => address.id === target) ?? null)
  const typed = toNumber(manualFee)
  const draft = { pickup, addressId: target, place, lines: items, subtotal, typedFee: numberProblem(typed, { max: limits.fee }) === null ? typed : null }
  // Distance terms and an address without a map point (a phone customer's, typed by the cook): the cook types the fee.
  // One hidden from an admin may be such an address too: the server then asks for the fee, else it counts its own.
  const kitchenKm = orderKm(terms, draft, order)
  const needsFee = !afterClose && place !== null && (typesFee(terms, kitchenKm) || (terms.mode === 'distance' && kitchenKm === undefined))
  // Nothing about the delivery is said before the chosen customer's addresses are here.
  const delivery = target !== null && place === null && personal.isLoading ? undefined : orderDelivery(terms, draft, order, afterClose)
  const gross = delivery && isPriced(delivery) ? subtotal + delivery.fee : null
  // An order from before step 19 may still have a discount: after the close it stays, but never grows.
  const discount = afterClose && gross !== null ? Math.min(order.discount, gross) : 0
  const total = gross === null ? null : gross - discount

  const fields = {
    addressId: target,
    items,
    paymentMethod: payment,
    comment: comment.trim() || null,
    fulfillment: pickup ? ('pickup' as const) : ('delivery' as const),
    deliveryFee: needsFee ? draft.typedFee : null,
  }

  // The answer goes into the cache at once, not after the reload: the same order opened again meanwhile must not show (and
  // be refused for) what it was before.
  const keep = (placed: PlacedOrder) => {
    client.setQueryData<MenuOrders>(keys.orders(menu.id), (known) =>
      known && { ...known, orders: known.orders.map((other) => (other.id === placed.order.id ? placed.order : other)) })
    return placed
  }
  const save = useSave(
    async () =>
      order
        ? keep(await api.put<PlacedOrder>(`/api/cook/orders/${order.id}`, { ...fields, expectedVersion: version } satisfies Api.CookChangeOrderRequest))
        : api.post<PlacedOrder>(`/api/cook/menus/${menu.id}/orders`, { clientRequestId: requestId, cookCustomerId: Number(customerId), ...fields } satisfies Api.CookPlaceOrderRequest),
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
  const cancel = useSave(
    async () => keep(await api.post<PlacedOrder>(`/api/cook/orders/${order!.id}/cancel`)),
    [keys.orders(menu.id), keys.today, keys.menu(menu.id)],
    () => navigation.back(),
  )

  // A second order for the same customer: open the existing one instead (SPEC "Mijoz Mini App'i" → "Qoidalar").
  const error = save.error
  const existing = error instanceof ApiError && error.code === 'already_ordered' && typeof error.body.existingOrderId === 'number'
    ? error.body.existingOrderId
    : null
  useEffect(() => {
    if (existing !== null) navigation.replace({ name: 'order-edit', menuId: menu.id, orderId: existing, notice: 'already_ordered' })
  }, [existing, menu.id, navigation])

  // Cook bonuses: a line the order had keeps its copy; a new line takes the menu row's bonuses (as the server does).
  const bonusCounts = countBonuses(items.map((line) => ({
    qty: line.qty,
    bonuses: order?.items.find((old) => old.menuItemId === line.menuItemId)?.bonuses
      ?? menu.items.find((item) => item.id === line.menuItemId)?.bonuses?.map((bonus) => bonus.name),
  })))
  const delta = afterClose && total !== null ? total - order.total : 0
  // No customer credit (owner, 2026-12-05): what was paid over the new total, or all of it on a cancel, goes back. Before
  // the close that is what the card receipt the cook confirmed covers: it is not in the ledger yet (step 16).
  const covered = afterClose ? order.paid : (order?.receiptPaid ?? 0)
  const refundOnSave = total !== null && total !== order?.total ? Math.max(0, covered - total) : 0
  // The question is about one sum: an edit that changes it takes the question away, and the next save asks anew.
  const [asked, setAsked] = useState<number | null>(null)
  if (asked !== null && asked !== refundOnSave) setAsked(null)
  const asking = asked === refundOnSave
  const { opener, inside } = useSwapFocus<HTMLButtonElement>(asking)

  const wrongQty = Object.fromEntries(sellable.map((item) => [`qty${item.id}`, numberProblem(toNumber(qty[item.id] ?? ''), { max: limits.orderPortions })]))
  const check = useFormCheck({
    customer: order || customer ? null : t('chooseCustomer'),
    // It comes with the customer: until there is one, one thing to do, not two.
    address: pickup || target !== null || !(order || customer) ? null : t('code_unknown_address'),
    fee: needsFee ? numberProblem(typed, { max: limits.fee, required: kitchenKm === undefined ? undefined : t('priceRequired') }) : null,
    ...wrongQty,
    items: items.length > 0 || Object.values(wrongQty).some(Boolean) ? null : t('orderNoItems'),
  })
  const submit = check.checked(() => (refundOnSave > 0 ? setAsked(refundOnSave) : save.mutate(undefined)))
  const native = useMainButton(locked || asking ? null : { text: t('saveOrder'), onClick: submit, loading: save.isPending })

  return (
    <form
      ref={check.form}
      noValidate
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
              onChange={(event) => chooseCustomer(all.find((candidate) => String(candidate.id) === event.target.value))}
              error={check.problem('customer')}
              options={[{ value: '', label: t('chooseCustomer') }, ...all.map((customer) => ({ value: String(customer.id), label: customer.phone ? `${customer.firstName} · ${customer.phone}` : customer.firstName }))]}
            />
            <Status text={byPhone && customer ? t('customerExists', { name: customer.firstName }) : null} />
            {/* Somebody else from here on: saved too early, the order must not go to the customer chosen before. */}
            <OpensForm label={t('newCustomer')} onOpen={() => chooseCustomer(undefined)}>
              {(first, close) => (
                <NewCustomer
                  first={first}
                  onChosen={(chosen, existed) => {
                    setAdded((current) => [...current.filter((known) => known.id !== chosen.id), chosen])
                    chooseCustomer(chosen, existed)
                    close()
                  }}
                />
              )}
            </OpensForm>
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
          <p className="mb-2 font-semibold">{t('orderPickup')}{terms.pickup.text ? ` · ${terms.pickup.text}` : ''}</p>
        ) : (
          <Select
            label={t('addressLabel')}
            value={target === null ? '' : addressId}
            onChange={(event) => chooseAddress(event.target.value)}
            error={check.problem('address')}
            disabled={afterClose}
            options={[
              { value: '', label: t(usual !== null || !(order || customer) ? 'customerAddress' : 'code_unknown_address') },
              ...(order && own !== null && !places.some((address) => address.id === own) ? [{ value: String(own), label: placeName(order.address) }] : []),
              ...(personal.data ?? []).map((address) => ({
                value: String(address.id),
                label: address.addressText ? `${placeName(address)} · ${address.addressText}` : placeName(address),
              })),
              ...addresses.map((address) => ({ value: String(address.id), label: address.name })),
            ]}
          />
        )}
        {needsFee && (
          <Field
            label={t('orderFormManualFee')}
            inputMode="numeric"
            hint={t('orderFormManualFeeHint')}
            value={manualFee}
            onChange={(event) => setManualFee(event.target.value)}
            error={check.problem('fee')}
          />
        )}
        {afterClose && !locked && <p className="mb-2 text-[13px] text-tg-hint">{t('orderClosedEditHint')}</p>}
        <LoadError query={personal} />
        {!afterClose && !pickup && !impersonating && customer?.managedByCook && (
          // Another customer closes it: what was typed there is not their address.
          <OpensForm key={customer.id} label={t('cookAddCustomerAddress')}>
            {(first, close) => (
              <NewCustomerAddress
                first={first}
                customerId={customer.id}
                onAdded={(address) => {
                  chooseAddress(String(address.id))
                  close()
                }}
              />
            )}
          </OpensForm>
        )}
      </Section>
      <Section title={t('menuDishes')}>
        {sellable.map((item) => (
          <Field
            key={item.id}
            label={t('qtyLabel', { name: item.name })}
            inputMode="numeric"
            plainHint
            hint={[
              item.kind === 'set' && componentsText(item.components),
              t('sum', { sum: money(item.price) }),
              // Marked by the cook, or no portions left.
              (item.soldOut || item.remaining === 0) && t('soldOutShort'),
            ].filter(Boolean).join(' · ')}
            value={qty[item.id] ?? '0'}
            onChange={(event) => setQty((current) => ({ ...current, [item.id]: event.target.value }))}
            error={check.problem(`qty${item.id}`)}
          />
        ))}
        <FieldProblem text={check.problem('items')} />
        <CookBonusLine total counts={bonusCounts} />
        <p>{t('custSubtotal', { sum: money(subtotal) })}</p>
        {delivery !== undefined && <DeliveryLine delivery={delivery} byDistance={terms.mode === 'distance'} />}
        {discount > 0 && <p>{t('custDiscount', { sum: money(discount) })}</p>}
        {total !== null && <p className="mt-3 border-t border-tg-line pt-3 text-xl font-extrabold">{t('totalSum', { sum: money(total) })}</p>}
        {delta !== 0 && (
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
        <TextArea label={t('comment')} value={comment} onChange={setComment} maxLength={limits.orderComment} />
      </Section>
      {refusedWith(error, 'request_id_in_use') ? (
        <Alert text={t('orderCancelledSince')} />
      ) : (
        !refusedWith(error, 'already_ordered') && <ErrorText error={error} />
      )}
      {notice === 'order_changed' && !error && <Alert text={t('code_order_changed')} />}
      {asking && (
        <div className="mb-3">
          <Question
            label={t('saveOrder')}
            hint={t('refundNotice', { amount: money(refundOnSave) })}
            confirmLabel={t('saveRefundConfirm')}
            onConfirm={check.checked(() => save.mutate(undefined))}
            onCancel={() => setAsked(null)}
            busy={save.isPending}
            safe={inside}
          />
        </div>
      )}
      {!native && !asking && !locked && (
        <SaveBar ref={opener} busy={save.isPending}>{t('saveOrder')}</SaveBar>
      )}
      {/* Again where the buttons would be: whoever has just pressed one here does not see the top of the form. */}
      {locked && <p className="mb-3 text-center font-semibold">{warning}</p>}
      {order && !locked && (
        <Section>
          <Confirm
            label={t('cancelOrder')}
            confirmLabel={t('cancelOrderConfirm')}
            hint={covered > 0 ? t('refundNotice', { amount: money(covered) }) : undefined}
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
  const terms = useDeliveryTerms()
  const addresses = useAddresses()
  const orders = useMenuOrders(orderId === undefined ? undefined : menuId)
  const order = orders.data?.orders.find((candidate) => candidate.id === orderId)
  // The terms and the addresses too: without them the form could not say what the order costs.
  const ready = menu.data && customers.data && terms.data && addresses.data && (orderId === undefined || order)
  const reads = [menu, customers, terms, addresses, orders]
  // An edit of an order somebody else changed meanwhile (or whose menu closed): the form starts again from what it is now.
  const [restarts, setRestarts] = useState(0)
  const restart = async () => {
    const loaded = await Promise.all([menu.refetch(), orders.refetch()])
    if (loaded.every((query) => query.isSuccess)) setRestarts((count) => count + 1)
  }

  return (
    <Screen title={orderId === undefined ? t('newOrderTitle') : t('orderTitle', { id: String(orderId) })}>
      {!ready && !reads.some(readFailed) && <Loading />}
      <LoadError query={reads} />
      {ready && (
        <OrderForm
          key={`${orderId ?? 'new'}-${restarts}`}
          menu={menu.data!}
          customers={customers.data!}
          terms={terms.data!}
          addresses={addresses.data!}
          order={order}
          notice={restarts > 0 ? 'order_changed' : notice}
          onOrderChanged={restart}
        />
      )}
    </Screen>
  )
}
