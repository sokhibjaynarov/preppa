import type { OrderFulfillment } from '../api/types.ts'
import type { DeliveryQuote } from './terms.ts'

/** The delivery written on an order: the cook's and the customer's copies of the order both have it. */
export type PlacedDelivery = {
  fulfillment: OrderFulfillment
  deliveryFee: number
  deliveryKm: number | null
  customerPaysDriver: boolean
}

type Lines = readonly { menuItemId: number; qty: number }[]

/**
 * An edit that leaves the order's address, the way of getting it and its lines as they are leaves its delivery too, whatever
 * the cook's terms say by now (the server's `OrderChangeRules.NeedsNewFee`). A pickup order has no address (null).
 */
export function keepsDelivery(
  order: PlacedDelivery & { addressId: number | null; items: Lines },
  draft: { pickup: boolean; addressId: number | null; lines: Lines },
): boolean {
  const moves = draft.pickup !== (order.fulfillment === 'pickup') || (!draft.pickup && draft.addressId !== order.addressId)
  const sameLines =
    draft.lines.length === order.items.length && draft.lines.every((line) => order.items.find((item) => item.menuItemId === line.menuItemId)?.qty === line.qty)
  return !moves && sameLines
}

/** That delivery in the words of a quote, as the customer's order screen tells it. */
export function placedDelivery(order: PlacedDelivery): DeliveryQuote {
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
