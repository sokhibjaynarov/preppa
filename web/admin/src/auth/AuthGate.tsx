import { useCallback, useState, type ReactNode } from 'react'
import { AdminSessionContext, SignOutContext, type SignOut } from './adminSessionContext.ts'
import { LoginPage } from './LoginPage.tsx'
import { clearSession, loadSession, saveSession, type AdminSession } from './session.ts'

export function AuthGate({ children }: { children: ReactNode }) {
  const [session, setSession] = useState<AdminSession | null>(loadSession)
  const [isExpired, setIsExpired] = useState(false)

  const handleSignedIn = useCallback((next: AdminSession) => {
    saveSession(next)
    setIsExpired(false)
    setSession(next)
  }, [])

  const signOut = useCallback<SignOut>((options) => {
    clearSession()
    setIsExpired(options?.expired === true)
    setSession(null)
  }, [])

  if (!session) return <LoginPage onSignedIn={handleSignedIn} isSessionExpired={isExpired} />
  return (
    <AdminSessionContext.Provider value={session}>
      <SignOutContext.Provider value={signOut}>{children}</SignOutContext.Provider>
    </AdminSessionContext.Provider>
  )
}
