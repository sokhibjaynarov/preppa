import { ApiError, createApiClient } from '../api/client.ts'
import type { ApiClient } from '../api/client.ts'

/**
 * A new token; or none: `refused` (the person has to open the app from the bot again), `changed` (they are something
 * else now, and the app starts over in the right mode by itself).
 */
export type Renewal = { token: string } | 'refused' | 'changed'

export type RenewableToken = {
  current(): string
  /** After a 401 of `refused`. Rejects without a connection: nothing is over then, the next request tries again. */
  renew(refused: string): Promise<Renewal>
}

/** 401 code of a customer whose data is erased (`POST /api/customer/forget`, here or in another cook's bot). */
export const ERASED = 'session_ended'

/** The session's token (12 hours). Requests refused at the same time wait for one renewal. */
export function renewableToken(first: string, again: () => Promise<Renewal>): RenewableToken {
  let token = first
  let pending: Promise<Renewal> | null = null

  return {
    current: () => token,
    renew: (refused) => {
      if (refused !== token) return Promise.resolve({ token })
      pending ??= again()
        .then((next) => {
          if (typeof next === 'object') token = next.token
          return next
        })
        .finally(() => {
          pending = null
        })
      return pending
    },
  }
}

/**
 * The API with a token that renews itself: a 401 asks for a new token and the request is repeated once (a 401 means the
 * server did nothing yet). `onOver`: there is none, with the 401 that said so. After `ERASED` none is asked for: signing in
 * would store the person anew, without their asking for it.
 */
export function renewingClient(session: RenewableToken, onOver: (error: ApiError) => void, fetchImpl?: typeof fetch): ApiClient {
  async function call<T>(request: (api: ApiClient) => Promise<T>): Promise<T> {
    const token = session.current()
    try {
      return await request(createApiClient(token, fetchImpl))
    } catch (error) {
      if (!(error instanceof ApiError) || error.status !== 401) throw error
      const next =
        error.code === ERASED
          ? 'refused'
          : await session.renew(token).catch((failure: unknown) => {
              // Without a connection nothing is over, unless the server has already said so: only such a 401 carries a code.
              if (error.code === null) throw failure
              return 'refused' as const
            })
      if (typeof next === 'object') return request(createApiClient(next.token, fetchImpl))
      if (next === 'refused') onOver(error)
      throw error
    }
  }

  return {
    get: (path, signal) => call((api) => api.get(path, signal)),
    post: (path, body) => call((api) => api.post(path, body)),
    put: (path, body) => call((api) => api.put(path, body)),
    patch: (path, body) => call((api) => api.patch(path, body)),
    delete: (path) => call((api) => api.delete(path)),
    upload: (path, file) => call((api) => api.upload(path, file)),
    postForm: (path, form) => call((api) => api.postForm(path, form)),
    blob: (path, signal) => call((api) => api.blob(path, signal)),
  }
}
