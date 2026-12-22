import { createContext, useContext } from 'react'
import type { MiniAppSession } from './authApi.ts'
import type { Renewal } from './renewal.ts'

/** `invalid-code`: an admin's one-time link (`#imp=`) that is unknown, used or expired. */
export type AuthErrorReason = 'no-bot' | 'outside-telegram' | 'invalid-code' | 'rejected' | 'network'

export type AuthState =
  | { status: 'loading' }
  /** `renew`: a new token when this one has run out (Telegram's own session; an admin's one-time code has none). */
  | { status: 'ready'; session: MiniAppSession; renew?: () => Promise<Renewal> }
  /** `retry`: only when trying again can help. */
  | { status: 'error'; reason: AuthErrorReason; retry?: () => void }

export const AuthContext = createContext<AuthState | null>(null)

export function useAuth(): AuthState {
  const state = useContext(AuthContext)
  if (!state) throw new Error('useAuth must be used inside <AuthProvider>')
  return state
}
