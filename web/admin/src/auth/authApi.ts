import { isAdminSession, type AdminSession } from './session.ts'

export class AuthRejectedError extends Error {
  constructor() {
    super('Telegram login rejected')
    this.name = 'AuthRejectedError'
  }
}

export class NotAdminError extends Error {
  constructor() {
    super('Telegram user is not an admin')
    this.name = 'NotAdminError'
  }
}

export async function signInAdmin(payload: Record<string, string | number>): Promise<AdminSession> {
  const response = await fetch('/api/auth/admin', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(payload),
  })
  if (response.status === 401 || response.status === 400) throw new AuthRejectedError()
  if (response.status === 403) throw new NotAdminError()
  if (!response.ok) throw new Error(`Admin sign-in failed with status ${response.status}`)

  const body: unknown = await response.json()
  if (!isAdminSession(body)) throw new Error('Admin sign-in returned a malformed response')
  return { token: body.token, expiresAt: body.expiresAt, userId: body.userId, role: body.role }
}
