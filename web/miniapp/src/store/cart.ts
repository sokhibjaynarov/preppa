import { useSyncExternalStore } from 'react'
import type * as Api from '../api/contract.generated.ts'

/** What the visitor chose of one day's menu. Kept in the browser: there is no sign-in, and Instagram closes its window at will. */
export type SiteCart = {
  /** Quantities by the id of the menu's row. */
  lines: Record<string, number>
  /** The cart's name for the server: saving it again changes the same one, and its link stays. */
  requestId: string
  /** The visitor went to Telegram with it. The next change starts another cart: the Mini App takes one over only once. */
  handedOver: boolean
}

type Carts = Record<string, SiteCart>
export type CartLine = { item: Api.StoreMenuItem; qty: number }

const KEY = 'preppa.site.carts'

function isCart(value: unknown): value is SiteCart {
  if (typeof value !== 'object' || value === null) return false
  const cart = value as Record<string, unknown>
  return typeof cart.requestId === 'string' && typeof cart.lines === 'object' && cart.lines !== null && Object.values(cart.lines).every(Number.isInteger)
}

function load(): Carts {
  try {
    const kept: unknown = JSON.parse(window.localStorage.getItem(KEY) ?? '{}')
    return Object.fromEntries(Object.entries(kept ?? {}).filter((entry): entry is [string, SiteCart] => isCart(entry[1])))
  } catch {
    // Blocked storage, or not ours: the carts last as long as the page.
    return {}
  }
}

let carts: Carts | null = null
const listeners = new Set<() => void>()

const read = (): Carts => (carts ??= load())

function write(next: Carts): void {
  carts = next
  try {
    window.localStorage.setItem(KEY, JSON.stringify(next))
  } catch {
    // As above.
  }
  listeners.forEach((listener) => listener())
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

export const useCart = (menuId: number | undefined): SiteCart | undefined => useSyncExternalStore(subscribe, () => (menuId === undefined ? undefined : read()[menuId]))

/** The first of these days with something chosen. */
export const dayWithCart = (days: Api.StoreDay[]) => days.find((day) => Object.values(read()[day.id]?.lines ?? {}).some((qty) => qty > 0))

export function setQty(menuId: number, itemId: number, qty: number): void {
  const cart = read()[menuId]
  const kept = cart && !cart.handedOver ? cart.requestId : globalThis.crypto.randomUUID()
  write({ ...read(), [menuId]: { lines: { ...cart?.lines, [itemId]: qty }, requestId: kept, handedOver: false } })
}

/** False: this cart went to Telegram before. */
export function handOver(menuId: number): boolean {
  const cart = read()[menuId]
  if (!cart || cart.handedOver) return false
  write({ ...read(), [menuId]: { ...cart, handedOver: true } })
  return true
}

/** The carts of days the site no longer shows. */
export function forgetOtherDays(days: Api.StoreDay[]): void {
  const kept = Object.fromEntries(Object.entries(read()).filter(([menuId]) => days.some((day) => String(day.id) === menuId)))
  if (Object.keys(kept).length !== Object.keys(read()).length) write(kept)
}

/** How many of a row one cart may hold (`WebCart.MaxQty` on the server). */
export const maxOf = (item: Api.StoreMenuItem) => (item.soldOut ? 0 : Math.min(99, item.remaining ?? 99))

/** The cart as the menu still has it. `cut`: something chosen ran out since. */
export function linesOf(cart: SiteCart | undefined, menu: Api.StoreMenuResponse | undefined): { lines: CartLine[]; cut: boolean; count: number; subtotal: number } {
  const lines = (menu?.items ?? []).map((item) => ({ item, qty: Math.min(cart?.lines[item.id] ?? 0, maxOf(item)) })).filter((line) => line.qty > 0)
  const count = lines.reduce((sum, line) => sum + line.qty, 0)
  const chosen = Object.values(cart?.lines ?? {}).reduce((sum, qty) => sum + qty, 0)
  return { lines, count, cut: menu !== undefined && count < chosen, subtotal: lines.reduce((sum, line) => sum + line.qty * line.item.price, 0) }
}
