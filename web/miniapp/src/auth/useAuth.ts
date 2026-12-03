import { createContext, useContext } from 'react'
import type { MiniAppSession } from './authApi.ts'

export type AuthErrorReason = 'no-bot' | 'outside-telegram' | 'rejected' | 'network'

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
