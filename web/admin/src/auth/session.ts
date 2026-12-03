export type AdminRole = 'owner' | 'support'

export type AdminSession = {
  token: string
  expiresAt: string
  userId: number
  role: AdminRole
}

const STORAGE_KEY = 'oshpazim.admin.session'

export function isAdminSession(value: unknown): value is AdminSession {
  if (typeof value !== 'object' || value === null) return false
  const v = value as Record<string, unknown>
  return (
    typeof v.token === 'string' &&
    v.token.length > 0 &&
    typeof v.expiresAt === 'string' &&
    !Number.isNaN(Date.parse(v.expiresAt)) &&
    typeof v.userId === 'number' &&
    (v.role === 'owner' || v.role === 'support')
  )
}

function isExpired(session: AdminSession): boolean {
  return Date.parse(session.expiresAt) <= Date.now()
}

export function loadSession(): AdminSession | null {
  try {
    const raw = sessionStorage.getItem(STORAGE_KEY)
    if (raw === null) return null
    const parsed: unknown = JSON.parse(raw)
    if (isAdminSession(parsed) && !isExpired(parsed)) return parsed
    clearSession()
    return null
  } catch {
    clearSession()
    return null
  }
}

export function saveSession(session: AdminSession): void {
  try {
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify(session))
  } catch {
    // Storage unavailable: the session lives in memory only.
  }
}

export function clearSession(): void {
  try {
    sessionStorage.removeItem(STORAGE_KEY)
  } catch {
    // Nothing to clear.
  }
}
