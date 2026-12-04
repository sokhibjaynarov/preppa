// sessionStorage can be missing or throw (private mode, blocked site data, previews): every access is guarded and the
// app works without it. Only per-session conveniences live here (the cart), never anything the server
// must know.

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
