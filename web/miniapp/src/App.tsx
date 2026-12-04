import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { Suspense, lazy, useMemo, useState } from 'react'
import { createApiClient } from './api/client.ts'
import { useAuth } from './auth/useAuth.ts'
import type { AuthErrorReason } from './auth/useAuth.ts'
import { t } from './i18n/index.ts'
import type { MessageKey } from './i18n/index.ts'
import { Loading } from './ui/ui.tsx'

// The cook panel is its own chunk: customers never download it.
const CookApp = lazy(() => import('./cook/CookApp.tsx').then((module) => ({ default: module.CookApp })))

const errorKeys: Record<AuthErrorReason, MessageKey> = {
  'no-bot': 'noBot',
  'outside-telegram': 'outsideTelegram',
  rejected: 'rejected',
  network: 'network',
}

function SignedIn({ token, isCook }: { token: string; isCook: boolean }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 5_000 } } }))
  const api = useMemo(() => createApiClient(token), [token])

  if (!isCook) {
    return (
      <main className="app">
        <h1>Oshpazim</h1>
        <p>{t('customerSoon')}</p>
      </main>
    )
  }

  return (
    <QueryClientProvider client={queryClient}>
      <Suspense fallback={<Loading />}>
        <CookApp api={api} />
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
    <main className="app">
      <h1>Oshpazim</h1>
      {auth.status === 'loading' && <p role="status">{t('loading')}</p>}
      {auth.status === 'error' && <p role="alert">{t(errorKeys[auth.reason])}</p>}
    </main>
  )
}
