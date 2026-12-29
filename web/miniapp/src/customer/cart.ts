import { useCallback, useMemo, useState } from 'react'
import type { CustomerMenu, CustomerOrder, OrderLineInput } from '../api/customerTypes.ts'
import type { PaymentMethod } from '../api/types.ts'
import { readSession, writeSession } from './storage.ts'

/** One menu's cart. Quantities are keyed by menu item id. */
export type Cart = {
  lines: Record<string, number>
  comment: string
  paymentMethod: PaymentMethod
  /**
   * The idempotency key of this cart's order, made at the first submit and kept until it succeeds: a retry after a
   * lost answer, or a double tap, repeats the same request and gets the same order back.
   */
  clientRequestId: string | null
  /** The customer's existing order this cart edits, or null for a new order. */
  editingOrderId: number | null
  /** The edited order's `version` when the cart was filled from it: the edit is refused if the order is another one by then. */
  orderVersion?: string | null
  /** The edited order's own quantities: they are the customer's already, on top of what is left. */
  original: Record<string, number>
  /** The address chosen for this order; null: the profile's default (or, when editing, the order's own). */
  addressId: number | null
  /** Step 19: the customer picks the order up (no address); null: not chosen yet (delivery). */
  pickup?: boolean | null
  /** The token of the site's cart it came from: the order says so. */
  webCart?: string | null
}

export const emptyCart: Cart = { lines: {}, comment: '', paymentMethod: 'cash', clientRequestId: null, editingOrderId: null, original: {}, addressId: null, pickup: null }

export type CartStore = {
  get: (menuId: number) => Cart
  set: (menuId: number, cart: Cart | null) => void
}

function isCart(value: unknown): value is Cart {
  if (typeof value !== 'object' || value === null) return false
  const cart = value as Record<string, unknown>
  return typeof cart.lines === 'object' && cart.lines !== null && typeof cart.comment === 'string' && typeof cart.paymentMethod === 'string'
}

function load(key: string): Cart | null {
  const raw = readSession(key)
  if (!raw) return null
  try {
    const parsed: unknown = JSON.parse(raw)
    return isCart(parsed) ? { ...emptyCart, ...parsed } : null
  } catch {
    return null
  }
}

/** Carts per menu, kept in memory and mirrored to sessionStorage (so onboarding or a reload keeps the choice). */
export function useCartStore(botId: number | null): CartStore {
  const [carts, setCarts] = useState<Record<number, Cart | null>>({})
  const keyOf = useCallback((menuId: number) => `preppa.cart.${botId ?? 0}.${menuId}`, [botId])

  const get = useCallback(
    (menuId: number) => (menuId in carts ? carts[menuId] : load(keyOf(menuId))) ?? emptyCart,
    [carts, keyOf],
  )
  const set = useCallback(
    (menuId: number, cart: Cart | null) => {
      writeSession(keyOf(menuId), cart === null ? null : JSON.stringify(cart))
      setCarts((current) => ({ ...current, [menuId]: cart }))
    },
    [keyOf],
  )

  return useMemo(() => ({ get, set }), [get, set])
}

export function cartFromOrder(order: CustomerOrder): Cart {
  const lines = Object.fromEntries(order.items.map((item) => [String(item.menuItemId), item.qty]))
  return {
    lines,
    comment: order.comment ?? '',
    paymentMethod: order.paymentMethod,
    clientRequestId: null,
    editingOrderId: order.id,
    orderVersion: order.version,
    addressId: null,
    pickup: order.fulfillment === 'pickup',
    original: { ...lines },
  }
}

/** The cart's lines that are on the menu, with quantities above zero. */
export function cartLines(cart: Cart, menu: CustomerMenu): OrderLineInput[] {
  return menu.items
    .map((item) => ({ menuItemId: item.id, qty: cart.lines[String(item.id)] ?? 0 }))
    .filter((line) => line.qty > 0)
}

export function cartSubtotal(cart: Cart, menu: CustomerMenu): number {
  return cartLines(cart, menu).reduce((sum, line) => sum + line.qty * (menu.items.find((item) => item.id === line.menuItemId)?.price ?? 0), 0)
}

/** How many of an item this cart may hold: what is left plus the edited order's own portions (99 without a limit). */
export function maxQty(cart: Cart, item: CustomerMenu['items'][number]): number {
  if (item.soldOut && !cart.original[String(item.id)]) return 0
  if (item.remaining === null) return 99
  return Math.min(99, item.remaining + (cart.original[String(item.id)] ?? 0))
}
