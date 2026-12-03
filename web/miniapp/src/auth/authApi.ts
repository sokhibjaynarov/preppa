export type Role = 'customer' | 'cook'

export type MiniAppSession = {
  token: string
  expiresAt: string
  userId: number
  cookId: number
  roles: Role[]
}

/** The server rejected the credentials (400 or 401). */
export class AuthRejectedError extends Error {
  constructor() {
    super('Mini App sign-in was rejected')
    this.name = 'AuthRejectedError'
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
      body: JSON.stringify({ botId, initData }),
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
