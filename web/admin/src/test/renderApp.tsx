import { render } from '@testing-library/react'
import { vi, type Mock } from 'vitest'
import { App } from '../App.tsx'
import { createQueryClient } from '../api/queryClient.ts'
import type { AdminRole } from '../auth/session.ts'

export type ApiCall = {
  method: string
  /** Path with query string, as the app requested it. */
  url: string
  /** JSON body parsed; a FormData body as `{ field: value }` (a file as its name). */
  body: unknown
}

type Handler = (call: ApiCall) => Response | Promise<Response>

export type ApiRoute = {
  method?: string
  /** Exact path (query string ignored) or a pattern tested against path + query. */
  path: string | RegExp
  respond: Handler
}

function matches(route: ApiRoute, call: ApiCall): boolean {
  if ((route.method ?? 'GET') !== call.method) return false
  if (typeof route.path === 'string') return call.url.split('?')[0] === route.path
  return route.path.test(call.url)
}

/** Stubs `fetch` with the given routes; anything else answers 404. Returns the mock and its calls. */
export function mockApi(routes: ApiRoute[]): { fetch: Mock; calls: ApiCall[] } {
  const calls: ApiCall[] = []
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = typeof input === 'string' ? input : input instanceof URL ? input.toString() : input.url
    const body =
      typeof init?.body === 'string'
        ? (JSON.parse(init.body) as unknown)
        : init?.body instanceof FormData
          ? Object.fromEntries([...init.body.entries()].map(([key, value]) => [key, typeof value === 'string' ? value : value.name]))
          : undefined
    const call: ApiCall = { method: init?.method ?? 'GET', url, body }
    calls.push(call)
    const route = routes.find((candidate) => matches(candidate, call))
    return route ? route.respond(call) : new Response(null, { status: 404 })
  })
  vi.stubGlobal('fetch', fetchMock)
  return { fetch: fetchMock, calls }
}

export function json(body: unknown, status = 200): Response {
  return Response.json(body, { status })
}

export function problem(status: number, errors?: Record<string, string[]>): Response {
  return new Response(JSON.stringify({ title: 'Problem', status, errors }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })
}

/** Signs in as `role` and renders the whole app at `path`. */
export function renderApp(path: string, role: AdminRole = 'owner', queryClient = createQueryClient({ retries: 0 })) {
  sessionStorage.setItem(
    'preppa.admin.session',
    JSON.stringify({
      token: 'jwt-token',
      expiresAt: new Date(Date.now() + 3_600_000).toISOString(),
      userId: 1,
      role,
    }),
  )
  window.history.pushState({}, '', path)
  return render(<App queryClient={queryClient} />)
}

/**
 * Testing Library collapses every whitespace in the DOM text (thin spaces too) but not in a
 * string matcher: match formatted numbers through this.
 */
export function normalized(text: string): string {
  return text.replace(/\s+/g, ' ').trim()
}
