import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query'
import { Suspense, lazy, useCallback, useEffect, useMemo, useState } from 'react'
import { ApiError, createApiClient } from './api/client.ts'
import type { ApiClient } from './api/client.ts'
import type * as Api from './api/contract.generated.ts'
import type { ImpersonationInfo, MiniAppSession } from './auth/authApi.ts'
import { readBotId, readStartParam } from './auth/launchParams.ts'
import { ERASED, renewableToken, renewingClient } from './auth/renewal.ts'
import type { Renewal } from './auth/renewal.ts'
import { useAuth } from './auth/useAuth.ts'
import type { AuthErrorReason } from './auth/useAuth.ts'
import { ImpersonationContext, endsOnUnauthorized, readOnlyApi } from './cook/impersonation.ts'
import type { Impersonation } from './cook/impersonation.ts'
import { cookLaunchRoutes } from './cook/launch.ts'
import { parseLaunch } from './customer/launch.ts'
import type { CustomerLaunch } from './customer/launch.ts'
import { clearStored } from './customer/storage.ts'
import { t } from './i18n/index.ts'
import type { MessageKey } from './i18n/index.ts'
import { closeMiniApp } from './telegram/sdk.ts'
import { Button, Loading, Screen } from './ui/ui.tsx'

// Each mode is its own chunk: customers never download the cook panel, and the other way round.
const CookApp = lazy(() => import('./cook/CookApp.tsx').then((module) => ({ default: module.CookApp })))
const CustomerApp = lazy(() => import('./customer/CustomerApp.tsx').then((module) => ({ default: module.CustomerApp })))

const errorKeys: Record<AuthErrorReason, MessageKey> = {
  'no-bot': 'noBot',
  'outside-telegram': 'outsideTelegram',
  'invalid-code': 'code_invalid_code',
  rejected: 'rejected',
  network: 'network',
}

const openPreview = (cookApi: ApiClient) => cookApi.post<Api.MiniAppPreviewResponse>('/api/auth/miniapp/preview')

/**
 * The cook's "Mijoz ko'rinishi": a separate, read-only customer session (`POST /api/auth/miniapp/preview`, asked with
 * the cook's token). The cook's own token is not a customer session; the server refuses every customer write of the
 * preview token (403 `cook_preview`). A fresh session each time the view opens. It runs out together with the cook's
 * token: a 401 asks for another one, and that request renews the cook's own session first.
 */
function CustomerPreview({
  cookApi,
  launch,
  botId,
  onExit,
  onOver,
}: {
  cookApi: ApiClient
  launch: CustomerLaunch
  botId: number | null
  onExit: () => void
  onOver: (error: ApiError) => void
}) {
  const session = useQuery({
    queryKey: ['preview-session'],
    queryFn: () => openPreview(cookApi),
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  })
  const token = session.data?.token
  const previewApi = useMemo(
    () => (token ? renewingClient(renewableToken(token, async () => ({ token: (await openPreview(cookApi)).token })), onOver) : null),
    [token, cookApi, onOver],
  )

  if (session.error) {
    return (
      <main className="mx-auto grid max-w-160 gap-3 p-4">
        <p role="alert" className="text-tg-danger">{t('network')}</p>
        <Button onClick={() => void session.refetch()}>{t('retryLoad')}</Button>
        <Button variant="link" onClick={onExit}>{t('custPreviewExit')}</Button>
      </main>
    )
  }

  if (!previewApi) return <Loading />
  return <CustomerApp api={previewApi} launch={launch} botId={botId} preview onExitPreview={onExit} />
}

/** The 401 codes that say why a session is over; any other has run out. */
const endings: Partial<Record<string, MessageKey>> = {
  /** The user no longer owns the cook ("Egasini bo'shatish" in the admin panel). */
  cook_owner_changed: 'code_cook_owner_changed',
  [ERASED]: 'code_session_ended',
}

const cannotRenew = (): Promise<Renewal> => Promise.resolve('refused')

/**
 * A signed-in person. A token that has run out is renewed under the screens; when it cannot be, the session is over and
 * nothing loaded stays on screen. Someone who is no longer the cook's owner is signed in again as what they are now
 * (`AuthProvider` then starts this over with the new session). A customer who had their data erased is not: with the screens
 * gone nothing asks the server any more, and the phone forgets what the app kept on it.
 */
function SignedIn({ session, renew = cannotRenew }: { session: MiniAppSession; renew?: () => Promise<Renewal> }) {
  const isCook = session.roles.includes('cook')
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 5_000 } } }))
  const [over, setOver] = useState<MessageKey | null>(null)
  const onOver = useCallback((error: ApiError) => setOver(endings[error.code ?? ''] ?? 'sessionExpired'), [])
  const onForgotten = useCallback(() => setOver('code_session_ended'), [])
  const api = useMemo(() => renewingClient(renewableToken(session.token, renew), onOver), [session.token, renew, onOver])
  const [botId] = useState(() => readBotId(window.location.search))
  const [launch] = useState(() => parseLaunch(window.location.search, readStartParam(), botId))
  const [preview, setPreview] = useState(false)

  const erased = over === 'code_session_ended'

  useEffect(() => {
    if (over) queryClient.clear()
    if (erased) clearStored()
  }, [over, erased, queryClient])

  if (erased) return <Farewell />
  if (over) return <Notice text={t(over)} />

  return (
    <QueryClientProvider client={queryClient}>
      <Suspense fallback={<Loading />}>
        {!isCook ? (
          <CustomerApp api={api} launch={launch} botId={botId} onForgotten={onForgotten} />
        ) : preview ? (
          <CustomerPreview cookApi={api} launch={launch} botId={botId} onExit={() => setPreview(false)} onOver={onOver} />
        ) : (
          <CookApp api={api} initialRoute={cookLaunchRoutes(launch.page)} onCustomerPreview={() => setPreview(true)} />
        )}
      </Suspense>
    </QueryClientProvider>
  )
}

/**
 * "Oshpaz nomidan kirish": an admin in the cook's panel, in a browser tab. A read-only session sends no write at all;
 * any 401 (ended elsewhere, 30 minutes, the admin removed) and the session's own end show "Sessiya tugadi" and drop
 * every loaded row. No "Mijoz ko'rinishi" (the server refuses it).
 */
function Impersonating({ session, info }: { session: MiniAppSession; info: ImpersonationInfo }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 5_000 } } }))
  const [ended, setEnded] = useState(false)
  const raw = useMemo(() => createApiClient(session.token), [session.token])
  const api = useMemo(() => endsOnUnauthorized(info.canWrite ? raw : readOnlyApi(raw), () => setEnded(true)), [raw, info.canWrite])

  useEffect(() => {
    const timer = window.setTimeout(() => setEnded(true), Math.max(0, Date.parse(session.expiresAt) - Date.now()))
    return () => window.clearTimeout(timer)
  }, [session.expiresAt])

  useEffect(() => {
    if (ended) queryClient.clear()
  }, [ended, queryClient])

  const impersonation = useMemo<Impersonation>(
    () => ({
      cookName: info.cookName,
      canWrite: info.canWrite,
      expiresAt: session.expiresAt,
      end: async () => {
        try {
          await raw.post('/api/auth/impersonation/end')
        } catch (error) {
          // Refused (already over: 401): the session has ended all the same. No answer: the button says so.
          if (!(error instanceof ApiError)) throw error
        }
        setEnded(true)
      },
    }),
    [raw, info.cookName, info.canWrite, session.expiresAt],
  )

  if (ended) return <Notice text={t('code_impersonation_ended')} />

  return (
    <QueryClientProvider client={queryClient}>
      <ImpersonationContext value={impersonation}>
        <Suspense fallback={<Loading />}>
          <CookApp api={api} />
        </Suspense>
      </ImpersonationContext>
    </QueryClientProvider>
  )
}

/** After "Ma'lumotlarimni o'chirish": all that is left is to close the app. */
function Farewell() {
  return (
    <main className="mx-auto max-w-160 px-4 pt-[calc(1rem+var(--app-top))]">
      <Screen title={t('code_session_ended')}>
        <Button variant="primary" onClick={closeMiniApp}>
          {t('closeApp')}
        </Button>
      </Screen>
    </main>
  )
}

function Notice({ text, status = 'alert', onRetry }: { text: string; status?: 'alert' | 'status'; onRetry?: () => void }) {
  return (
    <main className="mx-auto grid max-w-160 gap-3 p-4">
      <h1 className="text-[26px] font-extrabold">Preppa</h1>
      <p role={status} className={status === 'alert' ? 'text-tg-danger' : 'text-tg-hint'}>
        {text}
      </p>
      {onRetry && (
        <Button variant="primary" onClick={onRetry}>
          {t('retryLoad')}
        </Button>
      )}
    </main>
  )
}

export function App() {
  const auth = useAuth()

  if (auth.status === 'ready') {
    const { impersonation } = auth.session
    return impersonation ? (
      <Impersonating session={auth.session} info={impersonation} />
    ) : (
      <SignedIn key={auth.session.token} session={auth.session} renew={auth.renew} />
    )
  }

  return auth.status === 'loading' ? <Notice text={t('loading')} status="status" /> : <Notice text={t(errorKeys[auth.reason])} onRetry={auth.retry} />
}
