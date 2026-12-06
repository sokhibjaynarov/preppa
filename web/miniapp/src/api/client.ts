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

/** No answer from the server (offline, aborted by the network). */
export class NetworkError extends Error {
  constructor() {
    super('Network error')
    this.name = 'NetworkError'
  }
}

export type ApiClient = {
  get<T>(path: string, signal?: AbortSignal): Promise<T>
  post<T>(path: string, body?: unknown): Promise<T>
  put<T>(path: string, body: unknown): Promise<T>
  patch<T>(path: string, body: unknown): Promise<T>
  delete<T>(path: string): Promise<T>
  upload<T>(path: string, file: File): Promise<T>
}

/** Calls the same-origin `/api` (Caddy and the Vite dev server proxy it) with the session's bearer token. */
export function createApiClient(token: string, fetchImpl: typeof fetch = (...args) => fetch(...args)): ApiClient {
  return createHeaderClient({ Authorization: `Bearer ${token}` }, fetchImpl)
}

/** The same client with its own credential headers (the courier page sends `X-Courier-Token`, no bearer). */
export function createHeaderClient(credentials: Record<string, string>, fetchImpl: typeof fetch = (...args) => fetch(...args)): ApiClient {
  async function send<T>(method: string, path: string, body?: BodyInit, json = false, signal?: AbortSignal): Promise<T> {
    const headers: Record<string, string> = { ...credentials }
    if (json) headers['Content-Type'] = 'application/json'

    let response: Response
    try {
      response = await fetchImpl(path, { method, headers, body, signal })
    } catch (error) {
      if (signal?.aborted) throw error
      throw new NetworkError()
    }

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
  }
}
