import { createContext, useContext } from 'react'
import type { MiniAppSession } from './authApi.ts'

/** `invalid-code`: an admin's one-time link (`#imp=`) that is unknown, used or expired. */
export type AuthErrorReason = 'no-bot' | 'outside-telegram' | 'invalid-code' | 'rejected' | 'network'

export type AuthState =
  | { status: 'loading' }
  | { status: 'ready'; session: MiniAppSession }
  | { status: 'error'; reason: AuthErrorReason }

export const AuthContext = createContext<AuthState | null>(null)

export function useAuth(): AuthState {
  const state = useContext(AuthContext)
  if (!state) throw new Error('useAuth must be used inside <AuthProvider>')
  return state
}
