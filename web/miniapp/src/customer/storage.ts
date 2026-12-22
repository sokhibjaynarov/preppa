// sessionStorage can be missing or throw (private mode, blocked site data, previews): every access is guarded and the
// app works without it. Only per-session conveniences live here (the cart), never anything the server
// must know.

/** Everything the app keeps on the phone (carts with their comments, an address being typed): the person had their data erased. */
export function clearStored(): void {
  for (const area of ['sessionStorage', 'localStorage'] as const) {
    try {
      window[area].clear()
    } catch {
      // Nothing was stored.
    }
  }
}

export function readSession(key: string): string | null {
  try {
    return window.sessionStorage.getItem(key)
  } catch {
    return null
  }
}

export function writeSession(key: string, value: string | null): void {
  try {
    if (value === null) window.sessionStorage.removeItem(key)
    else window.sessionStorage.setItem(key, value)
  } catch {
    // Not stored: the value lives only in memory for this page.
  }
}
