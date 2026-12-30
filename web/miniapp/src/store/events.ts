import type * as Api from '../api/contract.generated.ts'

// The cook's two numbers about the site: who came and who went on to Telegram. No cookie and no name for a visitor: the
// browser itself remembers, for as long as its window is open, that it was counted today.

const KEY = 'preppa.site.visit'
const touches = ['pointerdown', 'touchstart', 'wheel', 'keydown'] as const

/** `keepalive`: the page may be left for Telegram while it is on its way. Nobody waits for the answer. */
function send(kind: Api.StoreEventKind): void {
  const body = JSON.stringify({ kind } satisfies Api.StoreEventRequest)
  void fetch('/api/store/events', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body, keepalive: true }).catch(() => {})
}

export const countHandOff = () => send('handoff')

/** Counts a visit once a person touches the page: Instagram opens every link by itself first, with JavaScript. */
export function countVisit(today: string): () => void {
  const stop = () => touches.forEach((touch) => window.removeEventListener(touch, count))
  const count = () => {
    stop()
    try {
      if (window.sessionStorage.getItem(KEY) === today) return
      window.sessionStorage.setItem(KEY, today)
    } catch {
      // Blocked storage: once a page.
    }
    send('visit')
  }
  touches.forEach((touch) => window.addEventListener(touch, count, { passive: true }))
  return stop
}
