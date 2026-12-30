import { useCallback, useEffect, useRef, useState } from 'react'
import type * as Api from '../api/contract.generated.ts'
import { handOver } from './cart.ts'
import type { CartLine, SiteCart } from './cart.ts'
import { countHandOff } from './events.ts'

const PAUSE_MS = 500
const TIMEOUT_MS = 10_000

/** `keepalive`: the page may be left for Telegram while it is on its way. Null: not saved, whatever the reason. */
async function save(body: string): Promise<string | null> {
  const controller = new AbortController()
  const timer = setTimeout(() => controller.abort(), TIMEOUT_MS)
  try {
    const answer = await fetch('/api/store/carts', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body, keepalive: true, signal: controller.signal })
    return answer.ok ? ((await answer.json()) as Api.StoreCartResponse).telegramUrl : null
  } catch {
    return null
  } finally {
    clearTimeout(timer)
  }
}

export type HandOff = {
  /** Where the button leads; null: the cart is being saved for the first time. */
  url: string | null
  /** The cart could not be saved: the link opens the menu without it. */
  failed: boolean
  retry: () => void
  /** The button was tapped. The link opens by itself: nothing here holds it up. */
  leave: () => void
}

/**
 * The link that takes the cart to Telegram. Instagram opens the app only from a tapped link with its address already in it,
 * so the cart is saved when its page opens and after every change, one request at a time, and never on the tap.
 */
export function useHandOff(day: Api.StoreDay, cart: SiteCart, lines: CartLine[]): HandOff {
  const request: Api.StoreCartRequest = { menuId: day.id, lines: lines.map(({ item, qty }) => ({ menuItemId: item.id, qty })), clientRequestId: cart.requestId }
  const body = JSON.stringify(request)
  const [saved, setSaved] = useState<{ body: string; requestId: string; url: string | null } | null>(null)
  const [busy, setBusy] = useState(false)
  const shown = useRef(true)
  useEffect(() => {
    shown.current = true
    return () => {
      shown.current = false
    }
  }, [])

  const empty = lines.length === 0
  const due = !empty && !busy && saved?.body !== body
  const first = saved === null || saved.requestId !== cart.requestId
  useEffect(() => {
    if (!due) return
    const timer = setTimeout(() => {
      setBusy(true)
      void save(body).then((url) => {
        if (!shown.current) return
        setSaved({ body, requestId: cart.requestId, url })
        setBusy(false)
      })
    }, first ? 0 : PAUSE_MS)
    return () => clearTimeout(timer)
  }, [due, first, body, cart.requestId])

  const failed = saved?.body === body && saved.url === null
  const link = saved?.requestId === cart.requestId ? saved.url : null
  return {
    url: failed ? day.orderUrl : link,
    failed,
    retry: useCallback(() => setSaved(null), []),
    leave: () => {
      // Tapped sooner than the last change was saved: it goes now, and the link's cart is the same one.
      if (!failed && saved?.body !== body) void save(body)
      if (handOver(day.id)) countHandOff()
    },
  }
}
