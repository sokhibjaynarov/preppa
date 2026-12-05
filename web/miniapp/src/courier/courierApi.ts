import { createHeaderClient } from '../api/client.ts'
import type { ApiClient } from '../api/client.ts'

/** The courier's client: the link token in `X-Courier-Token` (never in an API URL), no bearer token. */
export function createCourierClient(token: string, fetchImpl?: typeof fetch): ApiClient {
  return createHeaderClient({ 'X-Courier-Token': token }, fetchImpl)
}
