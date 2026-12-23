import type * as Api from '../api/contract.generated.ts'
import { limits, scrub } from './scrub.ts'

/**
 * Errors of the app on people's phones, sent to `POST /api/client-errors` (anonymous). Fire and forget: every answer is
 * ignored, nothing is retried, and a report never fails the page itself.
 */
export type ErrorKind = 'render' | 'chunk' | 'error' | 'unhandledrejection'

const MAX_REPORTS = 5

/** Not bugs: no connection, a request taken back, the browser's harmless notice, a foreign script with nothing to read. */
const ignored = /^(?:NetworkError|AuthNetworkError|AbortError)\b|ResizeObserver loop|^Script error\.?$/

let app: 'miniapp' | 'courier' | null = null
let route: string | undefined
const messages = new Set<string>()

/** The current screen's pattern ("/customer/order"), never the page's real address. */
export function setErrorRoute(pattern: string | undefined): void {
  route = pattern
}

function textsOf(error: unknown): { message: string; stack?: string } {
  if (error instanceof Error) return { message: `${error.name}: ${error.message}`, stack: error.stack }
  if (typeof error === 'string') return { message: error }
  // Never the content of an unknown object: it may be an answer of the API.
  return { message: Object.prototype.toString.call(error).slice(8, -1) }
}

export function reportError(kind: ErrorKind, error: unknown): void {
  if (!app || messages.size >= MAX_REPORTS) return
  try {
    const { message: text, stack } = textsOf(error)
    const message = scrub(text, limits.message)
    if (!message || ignored.test(message) || messages.has(message)) return
    messages.add(message)
    void fetch('/api/client-errors', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ app, kind, message, stack: stack ? scrub(stack, limits.stack) : undefined, route } satisfies Api.ClientErrorRequest),
      // Sent even when the page reloads right after; the courier's page address (its token) is no referrer.
      keepalive: true,
      credentials: 'omit',
      referrerPolicy: 'no-referrer',
    }).catch(() => {})
  } catch {
    // Reporting must never be the second error.
  }
}

/** Starts the reports of one page load. Returns the function that stops them (tests). */
export function watchErrors(name: 'miniapp' | 'courier'): () => void {
  app = name
  messages.clear()
  const onError = (event: ErrorEvent) => reportError('error', event.error ?? event.message)
  const onRejection = (event: PromiseRejectionEvent) => reportError('unhandledrejection', event.reason)
  window.addEventListener('error', onError)
  window.addEventListener('unhandledrejection', onRejection)
  return () => {
    app = null
    window.removeEventListener('error', onError)
    window.removeEventListener('unhandledrejection', onRejection)
  }
}
