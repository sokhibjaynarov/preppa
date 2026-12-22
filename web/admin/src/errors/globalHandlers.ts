import { reportError } from './report.ts'

/** When the last automatic reload happened, so that a chunk that stays missing does not reload forever. */
export const RELOAD_KEY = 'preppa.admin.chunkReload'
const RELOAD_GUARD_MS = 5 * 60_000

/** True once per guard window; false too when storage is unavailable, since a loop could not be noticed. */
function claimReload(now: number): boolean {
  try {
    const last = Number(sessionStorage.getItem(RELOAD_KEY))
    if (last > 0 && now - last < RELOAD_GUARD_MS) return false
    sessionStorage.setItem(RELOAD_KEY, String(now))
    return true
  } catch {
    return false
  }
}

/**
 * Reports what nothing else caught, and reloads once when a lazy chunk cannot be loaded (after a deploy the
 * open tab asks for files that are gone). Returns the removal of the listeners.
 */
export function installGlobalHandlers(reload: () => void = () => window.location.reload()): () => void {
  const onError = (event: ErrorEvent) => reportError('error', event.error ?? event.message)
  const onRejection = (event: PromiseRejectionEvent) => {
    if (event.reason instanceof Error && event.reason.name === 'AbortError') return
    reportError('unhandledrejection', event.reason)
  }
  const onPreloadError = (event: Event) => {
    reportError('chunk', (event as Event & { payload?: unknown }).payload ?? 'preload failed')
    if (claimReload(Date.now())) reload()
  }
  window.addEventListener('error', onError)
  window.addEventListener('unhandledrejection', onRejection)
  window.addEventListener('vite:preloadError', onPreloadError)
  return () => {
    window.removeEventListener('error', onError)
    window.removeEventListener('unhandledrejection', onRejection)
    window.removeEventListener('vite:preloadError', onPreloadError)
  }
}
