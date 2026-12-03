import { createContext, useContext } from 'react'
import type { AdminSession } from './session.ts'

export const AdminSessionContext = createContext<AdminSession | null>(null)

export function useAdminSession(): AdminSession {
  const session = useContext(AdminSessionContext)
  if (!session) throw new Error('useAdminSession must be used inside a signed-in AuthGate')
  return session
}
