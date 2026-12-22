import type { DeliveryTerms, Order } from '../api/types.ts'
import { customerView, kmBetween, quote } from '../delivery/terms.ts'
import type { DeliveryQuote } from '../delivery/terms.ts'

/** What the order form asks for, next to the order it edits (if it edits one). */
export type OrderDraft = {
  pickup: boolean
  /** Null: pickup, or no address chosen. */
  addressId: number | null
  /** Where that address is: from the lists, or the edited order's own copy while its address stays. */
  place: { lat: number | null; lng: number | null; hidden?: boolean } | null
  lines: readonly { menuItemId: number; qty: number }[]
  subtotal: number
  /** The fee the cook typed; null: none, or not a number. Counts only where the fee is typed (`typesFee`). */
  typedFee: number | null
}

/**
 * Km from the kitchen, as the server counts them for this order; null when the terms do not look at the distance or the
 * address has no map point. Undefined: the address is hidden from an admin acting as the cook, so only the server knows.
 */
export function orderKm(terms: DeliveryTerms, draft: OrderDraft, order?: Order): number | null | undefined {
  if (draft.pickup || (terms.mode !== 'distance' && terms.freeWithinKm === null)) return null
  if (draft.place?.hidden) return (draft.addressId === order?.addressId ? order?.deliveryKm : null) ?? undefined
  const { lat, lng } = draft.place ?? { lat: null, lng: null }
  return terms.kitchen !== null && lat !== null && lng !== null ? kmBetween(terms.kitchen, { lat, lng }) : null
}

/** The cook types the fee: distance terms, and no distance to count it from (the server's `TakesTypedFee`). */
export const typesFee = (terms: DeliveryTerms, km: number | null | undefined) => terms.mode === 'distance' && km === null

/**
 * The delivery the server will write on the order, by its own rules (`OrderChangeRules`, `OrderDelivery`): an order keeps
 * its fee after the close, and before it until it goes elsewhere, its lines change or another fee is typed; then, like a new
 * order, today's terms price it. Null: not known here (`orderKm`). Display only, the server decides.
 */
export function orderDelivery(terms: DeliveryTerms, draft: OrderDraft, order?: Order, afterClose = false): DeliveryQuote | null {
  const km = orderKm(terms, draft, order)
  const newFee = !draft.pickup && typesFee(terms, km) && draft.typedFee !== order?.deliveryFee
  if (order && (afterClose || !(moves(order, draft) || changesLines(order, draft) || newFee))) return frozen(order)
  if (km === undefined) return null
  return quote(customerView(terms), {
    pickup: draft.pickup,
    distanceKm: km,
    subtotal: draft.subtotal,
    portions: draft.lines.reduce((sum, line) => sum + line.qty, 0),
    manualFee: draft.typedFee ?? undefined,
  })
}

function moves(order: Order, draft: OrderDraft): boolean {
  return draft.pickup !== (order.fulfillment === 'pickup') || (!draft.pickup && draft.addressId !== order.addressId)
}

function changesLines(order: Order, draft: OrderDraft): boolean {
  return draft.lines.length !== order.items.length || draft.lines.some((line) => order.items.find((item) => item.menuItemId === line.menuItemId)?.qty !== line.qty)
}

/** The delivery the order was placed with, told as the customer's order screen tells it. */
function frozen(order: Order): DeliveryQuote {
  return {
    kind: order.fulfillment === 'pickup' ? 'pickup' : order.customerPaysDriver ? 'taxi' : order.deliveryFee === 0 ? 'free' : 'fee',
    fee: order.deliveryFee,
    freeBy: null,
    customerPaysDriver: order.customerPaysDriver,
    taxi: order.fulfillment === 'taxi',
    distanceKm: order.deliveryKm,
    fulfillment: order.fulfillment,
  }
}
