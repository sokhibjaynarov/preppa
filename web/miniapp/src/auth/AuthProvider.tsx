import { useEffect, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import { NetworkError } from '../api/client.ts'
import { AuthRejectedError, InvalidCodeError, exchangeImpersonationCode, signIn } from './authApi.ts'
import type { MiniAppSession } from './authApi.ts'
import { readBotId, readImpersonationCode, readInitData } from './launchParams.ts'
import { AuthContext } from './useAuth.ts'
import type { AuthErrorReason, AuthState } from './useAuth.ts'

type Launch =
  | { kind: 'telegram'; botId: number; initData: string }
  /** "Oshpaz nomidan kirish": an admin's one-time code, in a browser tab (no Telegram, no `?b=`). */
  | { kind: 'impersonation'; code: string }
  | { error: Extract<AuthErrorReason, 'no-bot' | 'outside-telegram' | 'invalid-code'> }

function readLaunch(): Launch {
  const code = readImpersonationCode()
  if (code !== null) return code ? { kind: 'impersonation', code } : { error: 'invalid-code' }
  const botId = readBotId(window.location.search)
  if (botId === null) return { error: 'no-bot' }
  const initData = readInitData()
  if (initData === null) return { error: 'outside-telegram' }
  return { kind: 'telegram', botId, initData }
}

const samePerson = (a: MiniAppSession, b: MiniAppSession) =>
  a.userId === b.userId && a.cookId === b.cookId && a.roles.join() === b.roles.join()

export function AuthProvider({ children }: { children: ReactNode }) {
  // Read once: the impersonation code leaves the URL as it is read.
  const [launch] = useState(readLaunch)
  const [attempt, setAttempt] = useState(0)
  const [result, setResult] = useState<AuthState>({ status: 'loading' })
  // The code works once: StrictMode's second effect run reuses the first exchange instead of sending the code again.
  const exchange = useRef<Promise<MiniAppSession> | null>(null)

  useEffect(() => {
    if ('error' in launch) return

    if (launch.kind === 'impersonation') {
      let active = true
      exchange.current ??= exchangeImpersonationCode(launch.code)
      exchange.current.then(
        (session) => {
          if (active) setResult({ status: 'ready', session })
        },
        (error: unknown) => {
          if (active) setResult({ status: 'error', reason: error instanceof InvalidCodeError ? 'invalid-code' : 'network' })
        },
      )
      return () => {
        active = false
      }
    }

    const { botId, initData } = launch
    const ready = (session: MiniAppSession): AuthState => ({
      status: 'ready',
      session,
      // The token lasts 12 hours and the server takes the same initData for 24.
      renew: async () => {
        let next: MiniAppSession
        try {
          next = await signIn(botId, initData)
        } catch (error) {
          if (error instanceof AuthRejectedError) return 'refused'
          throw new NetworkError()
        }
        if (samePerson(session, next)) return { token: next.token }
        setResult(ready(next))
        return 'changed'
      },
    })

    const controller = new AbortController()
    signIn(botId, initData, controller.signal).then(
      (session) => {
        if (!controller.signal.aborted) setResult(ready(session))
      },
      (error: unknown) => {
        if (controller.signal.aborted) return
        const retry = () => {
          setResult({ status: 'loading' })
          setAttempt((count) => count + 1)
        }
        setResult(error instanceof AuthRejectedError ? { status: 'error', reason: 'rejected' } : { status: 'error', reason: 'network', retry })
      },
    )
    return () => controller.abort()
  }, [launch, attempt])

  const state: AuthState = 'error' in launch ? { status: 'error', reason: launch.error } : result

  return <AuthContext value={state}>{children}</AuthContext>
}
