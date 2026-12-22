import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import type { ApiClient } from '../api/client.ts'
import type { CookRoute } from '../cook/routes.ts'
import { CookApp } from '../cook/CookApp.tsx'
import { ImpersonationContext } from '../cook/impersonation.ts'
import type { Impersonation } from '../cook/impersonation.ts'

type Options = {
  /** An admin acting as the cook ("Oshpaz nomidan kirish"). */
  impersonation?: Impersonation
  onCustomerPreview?: () => void
  /** The app's own (`App.tsx`, 5 s), for a test about what a save refreshes: without it every screen reads again as it opens. */
  staleTime?: number
}

/** Renders the cook app on `route` (or a stack) with a fresh query cache (no retries, so refusals show at once). */
export function renderCook(api: ApiClient, route: CookRoute | CookRoute[] = { name: 'today' }, options: Options = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: options.staleTime }, mutations: { retry: false } } })
  return render(
    <QueryClientProvider client={client}>
      <ImpersonationContext value={options.impersonation ?? null}>
        <CookApp api={api} initialRoute={route} onCustomerPreview={options.onCustomerPreview} />
      </ImpersonationContext>
    </QueryClientProvider>,
  )
}
