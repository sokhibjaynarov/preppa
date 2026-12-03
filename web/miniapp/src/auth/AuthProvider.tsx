import { useEffect, useState } from 'react'
import type { ReactNode } from 'react'
import { AuthRejectedError, signIn } from './authApi.ts'
import { readBotId, readInitData } from './launchParams.ts'
import { AuthContext } from './useAuth.ts'
import type { AuthState } from './useAuth.ts'

type Launch =
  | { botId: number; initData: string }
  | { error: 'no-bot' | 'outside-telegram' }

function readLaunch(): Launch {
  const botId = readBotId(window.location.search)
  if (botId === null) return { error: 'no-bot' }
  const initData = readInitData()
  if (initData === null) return { error: 'outside-telegram' }
  return { botId, initData }
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [launch] = useState(readLaunch)
  const [result, setResult] = useState<AuthState>({ status: 'loading' })

  useEffect(() => {
    if ('error' in launch) return
    const controller = new AbortController()
    signIn(launch.botId, launch.initData, controller.signal).then(
      (session) => {
        if (!controller.signal.aborted) setResult({ status: 'ready', session })
      },
      (error: unknown) => {
        if (controller.signal.aborted) return
        setResult({
          status: 'error',
          reason: error instanceof AuthRejectedError ? 'rejected' : 'network',
        })
      },
    )
    return () => controller.abort()
  }, [launch])

  const state: AuthState = 'error' in launch ? { status: 'error', reason: launch.error } : result

  return <AuthContext value={state}>{children}</AuthContext>
}
