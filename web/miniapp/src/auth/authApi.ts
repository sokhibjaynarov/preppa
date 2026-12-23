import type * as Api from '../api/contract.generated.ts'

export type Role = 'customer' | 'cook'

/** An admin acting as the cook ("Oshpaz nomidan kirish"): the cook's name for the banner and whether it may write. */
export type ImpersonationInfo = { cookName: string; canWrite: boolean }

export type MiniAppSession = {
  token: string
  expiresAt: string
  userId: number
  cookId: number
  roles: Role[]
  /** Only on a session from an admin's one-time code. */
  impersonation?: ImpersonationInfo
}

/** The server rejected the credentials (400 or 401). */
export class AuthRejectedError extends Error {
  constructor() {
    super('Mini App sign-in was rejected')
    this.name = 'AuthRejectedError'
  }
}

/** The admin's one-time code is unknown, used or expired (400 `invalid_code`). */
export class InvalidCodeError extends Error {
  constructor() {
    super('The impersonation code was rejected')
    this.name = 'InvalidCodeError'
  }
}

/** Any other failure: no connection or an unexpected status. */
export class AuthNetworkError extends Error {
  constructor() {
    super('Mini App sign-in failed')
    this.name = 'AuthNetworkError'
  }
}

function isMiniAppSession(value: unknown): value is MiniAppSession {
  if (typeof value !== 'object' || value === null) return false
  const v = value as Record<string, unknown>
  return (
    typeof v.token === 'string' &&
    typeof v.expiresAt === 'string' &&
    typeof v.userId === 'number' &&
    typeof v.cookId === 'number' &&
    Array.isArray(v.roles) &&
    v.roles.every((role) => role === 'customer' || role === 'cook')
  )
}

export async function signIn(
  botId: number,
  initData: string,
  signal?: AbortSignal,
): Promise<MiniAppSession> {
  let response: Response
  try {
    response = await fetch('/api/auth/miniapp', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ botId, initData } satisfies Api.MiniAppLoginRequest),
      signal,
    })
  } catch (error) {
    if (signal?.aborted) throw error
    throw new AuthNetworkError()
  }

  if (response.status === 400 || response.status === 401) throw new AuthRejectedError()
  if (!response.ok) throw new AuthNetworkError()

  let body: unknown
  try {
    body = (await response.json()) as unknown
  } catch (error) {
    if (signal?.aborted) throw error
    throw new AuthNetworkError()
  }
  if (!isMiniAppSession(body)) throw new AuthNetworkError()
  return body
}

/**
 * "Oshpaz nomidan kirish": the one-time code from `#imp=` for a cook session (`POST /api/auth/impersonation/exchange`,
 * anonymous). Single-use, so it is sent once and never retried; neither the code nor the token is logged.
 */
export async function exchangeImpersonationCode(code: string): Promise<MiniAppSession> {
  let response: Response
  try {
    response = await fetch('/api/auth/impersonation/exchange', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ code } satisfies Api.ImpersonationExchangeRequest),
    })
  } catch {
    throw new AuthNetworkError()
  }

  if (response.status === 400) throw new InvalidCodeError()
  if (!response.ok) throw new AuthNetworkError()

  let body: unknown
  try {
    body = (await response.json()) as unknown
  } catch {
    throw new AuthNetworkError()
  }
  if (!isMiniAppSession(body)) throw new AuthNetworkError()
  const { cookName, canWrite } = body as Record<string, unknown>
  if (typeof cookName !== 'string' || typeof canWrite !== 'boolean') throw new AuthNetworkError()
  const { token, expiresAt, userId, cookId, roles } = body
  return { token, expiresAt, userId, cookId, roles, impersonation: { cookName, canWrite } }
}
