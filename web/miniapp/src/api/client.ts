/** A failed API call: HTTP status plus the ProblemDetails `code` the server sends for every refusal it explains. */
export class ApiError extends Error {
  readonly status: number
  readonly code: string | null
  readonly body: Record<string, unknown>

  constructor(status: number, body: Record<string, unknown>) {
    super(`API ${status}${typeof body.code === 'string' ? ` ${body.code}` : ''}`)
    this.name = 'ApiError'
    this.status = status
    this.code = typeof body.code === 'string' ? body.code : null
    this.body = body
  }

  /** Field errors of a 400 ValidationProblem, if any. */
  get fieldErrors(): Record<string, string[]> {
    const errors = this.body.errors
    return typeof errors === 'object' && errors !== null ? (errors as Record<string, string[]>) : {}
  }
}

/** The server refused with this `code`. */
export function refusedWith(error: unknown, code: string): error is ApiError {
  return error instanceof ApiError && error.code === code
}

/** No answer from the server (offline, aborted by the network). */
export class NetworkError extends Error {
  constructor() {
    super('Network error')
    this.name = 'NetworkError'
  }
}

/**
 * A multipart upload (a receipt photo on mobile data) gives up after this long, so the button never spins without end:
 * the server answers within about 45 s even with R2 hung, and Cloudflare cuts a request at 100 s. A retry sends the
 * same request id, so a receipt that did arrive is not sent twice.
 */
export const uploadTimeoutMs = 90_000

export type ApiClient = {
  get<T>(path: string, signal?: AbortSignal): Promise<T>
  post<T>(path: string, body?: unknown): Promise<T>
  put<T>(path: string, body: unknown): Promise<T>
  patch<T>(path: string, body: unknown): Promise<T>
  delete<T>(path: string): Promise<T>
  upload<T>(path: string, file: File): Promise<T>
  /** POST of a multipart form (a receipt image with its request id); no answer within `uploadTimeoutMs` is a NetworkError. */
  postForm<T>(path: string, form: FormData): Promise<T>
  /** GET of a binary answer (a receipt image, never cached by the browser). */
  blob(path: string, signal?: AbortSignal): Promise<Blob>
}

/** Calls the same-origin `/api` (Caddy and the Vite dev server proxy it) with the session's bearer token. */
export function createApiClient(token: string, fetchImpl: typeof fetch = (...args) => fetch(...args)): ApiClient {
  return createHeaderClient({ Authorization: `Bearer ${token}` }, fetchImpl)
}

/** The same client with its own credential headers (the courier page sends `X-Courier-Token`, no bearer). */
export function createHeaderClient(credentials: Record<string, string>, fetchImpl: typeof fetch = (...args) => fetch(...args)): ApiClient {
  async function request(method: string, path: string, body?: BodyInit, json = false, signal?: AbortSignal, cache?: RequestCache): Promise<Response> {
    const headers: Record<string, string> = { ...credentials }
    if (json) headers['Content-Type'] = 'application/json'

    try {
      return await fetchImpl(path, cache ? { method, headers, body, signal, cache } : { method, headers, body, signal })
    } catch (error) {
      if (signal?.aborted) throw error
      throw new NetworkError()
    }
  }

  async function failure(response: Response): Promise<ApiError> {
    const text = await response.text()
    let parsed: unknown = null
    try {
      parsed = text ? JSON.parse(text) : null
    } catch {
      parsed = null
    }
    return new ApiError(response.status, typeof parsed === 'object' && parsed !== null ? (parsed as Record<string, unknown>) : {})
  }

  async function send<T>(method: string, path: string, body?: BodyInit, json = false, signal?: AbortSignal): Promise<T> {
    const response = await request(method, path, body, json, signal)
    if (response.status === 204) return undefined as T
    const text = await response.text()
    let parsed: unknown = null
    if (text) {
      try {
        parsed = JSON.parse(text)
      } catch {
        parsed = null
      }
    }

    if (!response.ok) {
      throw new ApiError(response.status, typeof parsed === 'object' && parsed !== null ? (parsed as Record<string, unknown>) : {})
    }

    return parsed as T
  }

  return {
    get: (path, signal) => send('GET', path, undefined, false, signal),
    post: (path, body) => send('POST', path, JSON.stringify(body ?? {}), true),
    put: (path, body) => send('PUT', path, JSON.stringify(body), true),
    patch: (path, body) => send('PATCH', path, JSON.stringify(body), true),
    delete: (path) => send('DELETE', path),
    upload: (path, file) => {
      const form = new FormData()
      form.append('file', file)
      return send('PUT', path, form)
    },
    postForm: async (path, form) => {
      const controller = new AbortController()
      const timer = setTimeout(() => controller.abort(), uploadTimeoutMs)
      try {
        return await send('POST', path, form, false, controller.signal)
      } catch (error) {
        if (controller.signal.aborted) throw new NetworkError()
        throw error
      } finally {
        clearTimeout(timer)
      }
    },
    blob: async (path, signal) => {
      const response = await request('GET', path, undefined, false, signal, 'no-store')
      if (!response.ok) throw await failure(response)
      return response.blob()
    },
  }
}
