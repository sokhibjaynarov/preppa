/** Field errors of an ASP.NET ValidationProblem: `{ field: [message] }`. */
export type FieldErrors = Record<string, string[]>

export class ApiError extends Error {
  readonly status: number
  /** The ProblemDetails title: a machine code such as `status_changed` where the server gives one. */
  readonly title: string | null
  readonly fieldErrors: FieldErrors
  /** How many rows stand in the way, where a refusal says it (`open_invoices`). */
  readonly count: number | null

  constructor(status: number, title: string | null, fieldErrors: FieldErrors, count: number | null = null) {
    super(title ?? `Request failed with status ${status}`)
    this.name = 'ApiError'
    this.status = status
    this.title = title
    this.fieldErrors = fieldErrors
    this.count = count
  }
}

type RequestOptions = {
  method?: 'GET' | 'POST' | 'PUT' | 'DELETE'
  /** JSON-serialised, or sent as is when it is a FormData (multipart). */
  body?: unknown
  signal?: AbortSignal
}

export type ApiClient = {
  /** JSON request; resolves to the parsed body (undefined for 204 and for an empty 202). */
  request<T>(path: string, options?: RequestOptions): Promise<T>
  /** GET of a file. */
  download(path: string, signal?: AbortSignal): Promise<Blob>
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null && !Array.isArray(value)
}

function toFieldErrors(value: unknown): FieldErrors {
  if (!isRecord(value)) return {}
  const errors: FieldErrors = {}
  for (const [field, messages] of Object.entries(value)) {
    if (Array.isArray(messages)) {
      errors[field] = messages.filter((m): m is string => typeof m === 'string')
    }
  }
  return errors
}

async function toApiError(response: Response): Promise<ApiError> {
  const contentType = response.headers.get('Content-Type') ?? ''
  if (contentType.includes('json')) {
    try {
      const problem: unknown = await response.json()
      if (isRecord(problem)) {
        const title = typeof problem.title === 'string' ? problem.title : null
        const count = typeof problem.count === 'number' ? problem.count : null
        return new ApiError(response.status, title, toFieldErrors(problem.errors), count)
      }
    } catch {
      // Not a ProblemDetails body.
    }
  }
  return new ApiError(response.status, null, {})
}

/**
 * Every admin call: relative `/api` (same origin through Caddy, Vite proxy in dev), the admin
 * bearer token, ProblemDetails into {@link ApiError}. A 401 means the session is gone.
 */
export function createApiClient(token: string, onUnauthorized: () => void): ApiClient {
  async function send(path: string, options: RequestOptions, accept: string): Promise<Response> {
    const headers: Record<string, string> = { Authorization: `Bearer ${token}`, Accept: accept }
    // A FormData body (a photo upload) sets its own multipart Content-Type with the boundary.
    const isForm = options.body instanceof FormData
    if (options.body !== undefined && !isForm) headers['Content-Type'] = 'application/json'
    const response = await fetch(path, {
      method: options.method ?? 'GET',
      headers,
      body: options.body === undefined ? undefined : isForm ? (options.body as FormData) : JSON.stringify(options.body),
      signal: options.signal,
    })
    if (response.status === 401) {
      onUnauthorized()
      throw new ApiError(401, null, {})
    }
    if (!response.ok) throw await toApiError(response)
    return response
  }

  return {
    async request<T>(path: string, options: RequestOptions = {}): Promise<T> {
      const response = await send(path, options, 'application/json')
      if (response.status === 204) return undefined as T
      // 202 Accepted carries no body.
      if (response.status === 202) return undefined as T
      return (await response.json()) as T
    },
    async download(path: string, signal?: AbortSignal): Promise<Blob> {
      const response = await send(path, { signal }, '*/*')
      return response.blob()
    },
  }
}
