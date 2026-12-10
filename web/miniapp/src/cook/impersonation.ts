import { createContext, useContext } from 'react'
import { ApiError } from '../api/client.ts'
import type { ApiClient } from '../api/client.ts'

/**
 * "Oshpaz nomidan kirish" (SPEC "Rollar, kirish va xavfsizlik"): an admin sees the cook's panel in a browser tab, from a
 * one-time code. The server is the gate (403 `impersonation_read_only` / `impersonation_not_allowed`, 401 once the
 * session is over); the panel only says so early and hides what is never allowed.
 */
export type Impersonation = {
  cookName: string
  /** The owner's write session; else read only. */
  canWrite: boolean
  /** When the session ends by itself (30 minutes at most), an ISO instant. */
  expiresAt: string
  /** "Chiqish": ends the session on the server, then the panel shows "Sessiya tugadi". */
  end(): Promise<void>
}

export const ImpersonationContext = createContext<Impersonation | null>(null)

/** The admin acting as the cook; null in the cook's own session. */
export function useImpersonation(): Impersonation | null {
  return useContext(ImpersonationContext)
}

/** A read-only impersonation session: writes are refused before they are sent. */
export function useReadOnly(): boolean {
  const impersonation = useImpersonation()
  return impersonation !== null && !impersonation.canWrite
}

/** The refusal the server would give a read-only session's write; shown as "Faqat ko'rish rejimi…". */
export function readOnlyRefusal(): ApiError {
  return new ApiError(403, { code: 'impersonation_read_only' })
}

/** Reads go through; every write is refused without a request (any direct call, not only `useSave`). */
export function readOnlyApi(api: ApiClient): ApiClient {
  const refuse = () => Promise.reject(readOnlyRefusal())
  return { get: api.get, post: refuse, put: refuse, patch: refuse, delete: refuse, upload: refuse, postForm: refuse, blob: api.blob }
}

/**
 * Any 401 means the session is over ("Chiqish" elsewhere, 30 minutes, the admin removed or their role changed): the
 * server adds `impersonation_ended` only sometimes, so the status alone decides.
 */
export function endsOnUnauthorized(api: ApiClient, onEnded: () => void, code?: string): ApiClient {
  function watch<T>(request: Promise<T>): Promise<T> {
    return request.catch((error: unknown) => {
      if (error instanceof ApiError && error.status === 401 && (code === undefined || error.code === code)) onEnded()
      throw error
    })
  }

  return {
    get: (path, signal) => watch(api.get(path, signal)),
    post: (path, body) => watch(api.post(path, body)),
    put: (path, body) => watch(api.put(path, body)),
    patch: (path, body) => watch(api.patch(path, body)),
    delete: (path) => watch(api.delete(path)),
    upload: (path, file) => watch(api.upload(path, file)),
    postForm: (path, form) => watch(api.postForm(path, form)),
    blob: (path, signal) => watch(api.blob(path, signal)),
  }
}
