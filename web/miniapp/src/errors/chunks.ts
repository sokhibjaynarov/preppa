import { readSession, writeSession } from '../customer/storage.ts'

/** Set when the page has reloaded itself: at most once a session, so a file that never loads cannot loop. */
const RELOADED_KEY = 'preppa.reloaded'

const failedImports = new WeakSet<object>()
let oneTimePage = false

/**
 * Remembers the errors of lazy files that did not load (`vite:preloadError`): after a deploy an open page asks for a
 * file that is gone. The error itself goes on to whoever imported the file: a screen's boundary reloads the page, the
 * map offers the bot instead.
 */
export function watchChunks(): () => void {
  const onPreloadError = (event: WindowEventMap['vite:preloadError']) => failedImports.add(event.payload)
  window.addEventListener('vite:preloadError', onPreloadError)
  return () => window.removeEventListener('vite:preloadError', onPreloadError)
}

export function isChunkError(error: unknown): boolean {
  return typeof error === 'object' && error !== null && failedImports.has(error)
}

/** "Oshpaz nomidan kirish": the page was opened by a code that works once, so a reload cannot sign in again. */
export function keepOneTimePage(keep = true): void {
  oneTimePage = keep
}

/**
 * Reloads the page for a missing file: once a session, not for a one-time page, and not offline (the browser's own error
 * page would replace the app). Returns whether it does; else the person decides, with "Qayta yuklash".
 */
export function reloadItself(): boolean {
  if (oneTimePage || navigator.onLine === false || readSession(RELOADED_KEY) !== null) return false
  writeSession(RELOADED_KEY, '1')
  // No sessionStorage (blocked site data): nothing would stop a loop.
  if (readSession(RELOADED_KEY) === null) return false
  reloadPage()
  return true
}

/**
 * "Qayta yuklash". The address stays as it is: it holds the bot, the courier's link and Telegram's launch parameters
 * (`#tgWebAppData`), so the same person is signed in again.
 */
export function reloadPage(): void {
  // An empty code reads as "the link is used, open it from the admin panel again", not as a page outside Telegram.
  if (oneTimePage) window.location.hash = 'imp='
  window.location.reload()
}
