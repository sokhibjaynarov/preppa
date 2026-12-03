import { useCallback, useState, type ReactNode } from 'react'
import { AdminSessionContext } from './adminSessionContext.ts'
import { LoginPage } from './LoginPage.tsx'
import { loadSession, saveSession, type AdminSession } from './session.ts'

export function AuthGate({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<AdminSession | null>(loadSession)

  const handleSignedIn = useCallback((next: AdminSession) => {
    saveSession(next)
    setSession(next)
  }, [])

  if (!session) return <LoginPage onSignedIn={handleSignedIn} />
  return <AdminSessionContext.Provider value={session}>{children}</AdminSessionContext.Provider>
}
