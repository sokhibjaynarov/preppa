import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import type { ApiClient } from '../api/client.ts'
import { CustomerApp } from '../customer/CustomerApp.tsx'
import type { CustomerLaunch } from '../customer/launch.ts'

/** Renders the customer app with a fresh query cache (no retries, so refusals show at once). */
export function renderCustomer(api: ApiClient, launch: Partial<CustomerLaunch> = {}, options: { preview?: boolean } = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  const view = render(
    <QueryClientProvider client={client}>
      <CustomerApp api={api} launch={{ menuId: 5, groupRef: null, page: null, webCart: null, ...launch }} botId={42} preview={options.preview} />
    </QueryClientProvider>,
  )
  // The cache, for a test that makes a background refetch happen now instead of in 30 seconds.
  return { ...view, client }
}
