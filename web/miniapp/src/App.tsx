import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query'
import { Suspense, lazy, useCallback, useEffect, useMemo, useState } from 'react'
import { ApiError, createApiClient } from './api/client.ts'
import type { ApiClient } from './api/client.ts'
import type { ImpersonationInfo, MiniAppSession } from './auth/authApi.ts'
import { readBotId, readStartParam } from './auth/launchParams.ts'
import { useAuth } from './auth/useAuth.ts'
import type { AuthErrorReason } from './auth/useAuth.ts'
import { ImpersonationContext, endsOnUnauthorized, readOnlyApi } from './cook/impersonation.ts'
import type { Impersonation } from './cook/impersonation.ts'
import { cookLaunchRoutes } from './cook/launch.ts'
import { parseLaunch } from './customer/launch.ts'
import type { CustomerLaunch } from './customer/launch.ts'
import { t } from './i18n/index.ts'
import type { MessageKey } from './i18n/index.ts'
import { Button, Loading } from './ui/ui.tsx'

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

type PreviewSession = { token: string; expiresAt: string }

/**
 * The cook's "Mijoz ko'rinishi": a separate, read-only customer session (`POST /api/auth/miniapp/preview`, asked with
 * the cook's token). The cook's own token is not a customer session; the server refuses every customer write of the
 * preview token (403 `cook_preview`). A fresh session each time the view opens.
 */
function CustomerPreview({
  cookApi,
  launch,
  botId,
  onExit,
  onOwnerChanged,
}: {
  cookApi: ApiClient
  launch: CustomerLaunch
  botId: number | null
  onExit: () => void
  onOwnerChanged: () => void
}) {
  const session = useQuery({
    queryKey: ['preview-session'],
    queryFn: () => cookApi.post<PreviewSession>('/api/auth/miniapp/preview'),
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  })
  const token = session.data?.token
  const previewApi = useMemo(
    () => (token ? endsOnUnauthorized(createApiClient(token), onOwnerChanged, OWNER_CHANGED) : null),
    [token, onOwnerChanged],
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

/** 401 code of a cook token whose user no longer owns the cook ("Egasini bo'shatish" in the admin panel). */
const OWNER_CHANGED = 'cook_owner_changed'

function SignedIn({ token, isCook }: { token: string; isCook: boolean }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 5_000 } } }))
  const [ownerChanged, setOwnerChanged] = useState(false)
  const onOwnerChanged = useCallback(() => setOwnerChanged(true), [])
  const api = useMemo(
    () => (isCook ? endsOnUnauthorized(createApiClient(token), onOwnerChanged, OWNER_CHANGED) : createApiClient(token)),
    [token, isCook, onOwnerChanged],
  )
  const [botId] = useState(() => readBotId(window.location.search))
  const [launch] = useState(() => parseLaunch(window.location.search, readStartParam(), botId))
  const [preview, setPreview] = useState(false)

  useEffect(() => {
    if (ownerChanged) queryClient.clear()
  }, [ownerChanged, queryClient])

  // The panel's data is no longer theirs: nothing loaded stays on screen; reopening signs them in as what they are now.
  if (ownerChanged) return <Notice text={t('code_cook_owner_changed')} />

  return (
    <QueryClientProvider client={queryClient}>
      <Suspense fallback={<Loading />}>
        {!isCook ? (
          <CustomerApp api={api} launch={launch} botId={botId} />
        ) : preview ? (
          <CustomerPreview cookApi={api} launch={launch} botId={botId} onExit={() => setPreview(false)} onOwnerChanged={onOwnerChanged} />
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

function Notice({ text, status = 'alert' }: { text: string; status?: 'alert' | 'status' }) {
  return (
    <main className="mx-auto grid max-w-160 gap-3 p-4">
      <h1 className="text-[26px] font-extrabold">Oshpazim</h1>
      <p role={status} className={status === 'alert' ? 'text-tg-danger' : 'text-tg-hint'}>
        {text}
      </p>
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
      <SignedIn token={auth.session.token} isCook={auth.session.roles.includes('cook')} />
    )
  }

  return auth.status === 'loading' ? <Notice text={t('loading')} status="status" /> : <Notice text={t(errorKeys[auth.reason])} />
}
