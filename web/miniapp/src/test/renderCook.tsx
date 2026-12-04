import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import type { ApiClient } from '../api/client.ts'
import type { CookRoute } from '../cook/routes.ts'
import { CookApp } from '../cook/CookApp.tsx'

/** Renders the cook app on `route` with a fresh query cache (no retries, so refusals show at once). */
export function renderCook(api: ApiClient, route: CookRoute = { name: 'today' }) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  return render(
    <QueryClientProvider client={client}>
      <CookApp api={api} initialRoute={route} />
    </QueryClientProvider>,
  )
}
