import { vi } from 'vitest'
import type { ApiClient } from '../api/client.ts'

type Handler = (body: unknown) => unknown

/**
 * An ApiClient whose answers come from a table keyed "METHOD /path" (query string included). A handler may throw
 * (e.g. an ApiError) to simulate a refusal. Every call is recorded.
 */
export function fakeApi(routes: Record<string, unknown | Handler>) {
  const calls: { method: string; path: string; body?: unknown }[] = []

  function answer(method: string, path: string, body?: unknown): Promise<never> {
    calls.push({ method, path, body })
    const key = `${method} ${path}`
    if (!(key in routes)) return Promise.reject(new Error(`No fake answer for ${key}`))
    const route = routes[key]
    try {
      const value = typeof route === 'function' ? (route as Handler)(body) : route
      if (value instanceof Promise) return value as Promise<never> // a held answer: the test resolves it
      if (value instanceof Blob) return Promise.resolve(value as never)
      return Promise.resolve(structuredClone(value) as never)
    } catch (error) {
      return Promise.reject(error)
    }
  }

  const api: ApiClient = {
    get: vi.fn((path: string) => answer('GET', path)),
    post: vi.fn((path: string, body?: unknown) => answer('POST', path, body)),
    put: vi.fn((path: string, body: unknown) => answer('PUT', path, body)),
    patch: vi.fn((path: string, body: unknown) => answer('PATCH', path, body)),
    delete: vi.fn((path: string) => answer('DELETE', path)),
    upload: vi.fn((path: string, file: File) => answer('UPLOAD', path, file)),
    postForm: vi.fn((path: string, form: FormData) => answer('FORM', path, form)),
    // A binary answer: the route's value is the Blob itself (an ApiError handler simulates a refusal).
    blob: vi.fn((path: string) => answer('BLOB', path)),
  }

  return { api, calls, routes }
}
