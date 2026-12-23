import type * as Api from '../api/contract.generated.ts'
import { routePattern } from './routePattern.ts'
import { MAX_MESSAGE, MAX_STACK, scrub } from './scrub.ts'

export type ErrorKind = 'render' | 'chunk' | 'error' | 'unhandledrejection'

/** Per page load: a broken screen may throw on every render. */
export const MAX_REPORTS = 5

const sent = new Set<string>()

const CHUNK_FAILURE = /dynamically imported module|importing a module script failed|unable to preload|module script/i

export function isChunkError(error: unknown): boolean {
  return CHUNK_FAILURE.test(messageOf(error))
}

function messageOf(error: unknown): string {
  return error instanceof Error ? `${error.name}: ${error.message}` : String(error)
}

/** Sends one error to the server, scrubbed; the answer is ignored and nothing is retried. */
export function reportError(kind: ErrorKind, error: unknown): void {
  const message = scrub(messageOf(error), MAX_MESSAGE)
  if (sent.size >= MAX_REPORTS || sent.has(message)) return
  sent.add(message)
  const stack = error instanceof Error && error.stack ? scrub(error.stack, MAX_STACK) : undefined
  const body = JSON.stringify({ app: 'admin', kind, message, stack, route: routePattern(window.location.pathname) } satisfies Api.ClientErrorRequest)
  try {
    void fetch('/api/client-errors', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body,
      // Survives the reload that follows a missing chunk.
      keepalive: true,
    }).catch(() => undefined)
  } catch {
    // Reporting must never cause a second error.
  }
}

/** A new page load starts over (tests). */
export function resetReports(): void {
  sent.clear()
}
