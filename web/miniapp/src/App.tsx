import { QueryClient, QueryClientProvider, useQuery } from '@tanstack/react-query'
import { Suspense, lazy, useMemo, useState } from 'react'
import { createApiClient } from './api/client.ts'
import type { ApiClient } from './api/client.ts'
import { readBotId, readStartParam } from './auth/launchParams.ts'
import { useAuth } from './auth/useAuth.ts'
import type { AuthErrorReason } from './auth/useAuth.ts'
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
  rejected: 'rejected',
  network: 'network',
}

type PreviewSession = { token: string; expiresAt: string }

/**
 * The cook's "Mijoz ko'rinishi": a separate, read-only customer session (`POST /api/auth/miniapp/preview`, asked with
 * the cook's token). The cook's own token is not a customer session; the server refuses every customer write of the
 * preview token (403 `cook_preview`). A fresh session each time the view opens.
 */
function CustomerPreview({ cookApi, launch, botId, onExit }: { cookApi: ApiClient; launch: CustomerLaunch; botId: number | null; onExit: () => void }) {
  const session = useQuery({
    queryKey: ['preview-session'],
    queryFn: () => cookApi.post<PreviewSession>('/api/auth/miniapp/preview'),
    staleTime: Infinity,
    gcTime: 0,
    retry: false,
  })
  const token = session.data?.token
  const previewApi = useMemo(() => (token ? createApiClient(token) : null), [token])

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

function SignedIn({ token, isCook }: { token: string; isCook: boolean }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 5_000 } } }))
  const api = useMemo(() => createApiClient(token), [token])
  const [botId] = useState(() => readBotId(window.location.search))
  const [launch] = useState(() => parseLaunch(window.location.search, readStartParam(), botId))
  const [preview, setPreview] = useState(false)

  return (
    <QueryClientProvider client={queryClient}>
      <Suspense fallback={<Loading />}>
        {!isCook ? (
          <CustomerApp api={api} launch={launch} botId={botId} />
        ) : preview ? (
          <CustomerPreview cookApi={api} launch={launch} botId={botId} onExit={() => setPreview(false)} />
        ) : (
          <CookApp api={api} initialRoute={cookLaunchRoutes(launch.page)} onCustomerPreview={() => setPreview(true)} />
        )}
      </Suspense>
    </QueryClientProvider>
  )
}

export function App() {
  const auth = useAuth()

  if (auth.status === 'ready') {
    return <SignedIn token={auth.session.token} isCook={auth.session.roles.includes('cook')} />
  }

  return (
    <main className="mx-auto grid max-w-160 gap-3 p-4">
      <h1 className="text-[26px] font-extrabold">Oshpazim</h1>
      {auth.status === 'loading' && <p role="status" className="text-tg-hint">{t('loading')}</p>}
      {auth.status === 'error' && <p role="alert" className="text-tg-danger">{t(errorKeys[auth.reason])}</p>}
    </main>
  )
}
