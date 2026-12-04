import { LinkProvider } from '@astryxdesign/core/Link'
import { QueryClientProvider, type QueryClient } from '@tanstack/react-query'
import { useMemo, useState, type ReactNode } from 'react'
import { BrowserRouter } from 'react-router'
import { ApiContext } from './api/apiContext.ts'
import { createApiClient } from './api/client.ts'
import { createQueryClient } from './api/queryClient.ts'
import { useAdminSession, useSignOut } from './auth/adminSessionContext.ts'
import { RouterLink } from './routing/RouterLink.tsx'

type Props = {
  children: ReactNode
  /** Tests pass a client without retries. */
  queryClient?: QueryClient
}

/**
 * Lives inside the signed-in AuthGate: signing out unmounts it, so the query cache (with the
 * owner's unmasked phones) never outlives the session.
 */
export function AdminProviders({ children, queryClient }: Props) {
  const session = useAdminSession()
  const signOut = useSignOut()
  const [client] = useState(() => queryClient ?? createQueryClient())
  const api = useMemo(
    () => createApiClient(session.token, () => signOut({ expired: true })),
    [session.token, signOut],
  )

  return (
    <QueryClientProvider client={client}>
      <ApiContext.Provider value={api}>
        <BrowserRouter>
          <LinkProvider component={RouterLink}>{children}</LinkProvider>
        </BrowserRouter>
      </ApiContext.Provider>
    </QueryClientProvider>
  )
}
