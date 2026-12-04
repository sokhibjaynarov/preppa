import { createContext, useContext } from 'react'
import type { AdminSession } from './session.ts'

export const AdminSessionContext = createContext<AdminSession | null>(null)

/** Ends the session; `expired` shows the "session expired" notice on the login page. */
export type SignOut = (options?: { expired?: boolean }) => void

export const SignOutContext = createContext<SignOut | null>(null)

export function useAdminSession(): AdminSession {
  const session = useContext(AdminSessionContext)
  if (!session) throw new Error('useAdminSession must be used inside a signed-in AuthGate')
  return session
}

export function useSignOut(): SignOut {
  const signOut = useContext(SignOutContext)
  if (!signOut) throw new Error('useSignOut must be used inside a signed-in AuthGate')
  return signOut
}

export function useIsOwner(): boolean {
  return useAdminSession().role === 'owner'
}
