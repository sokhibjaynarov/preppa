import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render } from '@testing-library/react'
import type { ApiClient } from '../api/client.ts'
import { CustomerApp } from '../customer/CustomerApp.tsx'
import type { CustomerLaunch } from '../customer/launch.ts'

/** Renders the customer app with a fresh query cache (no retries, so refusals show at once). */
export function renderCustomer(api: ApiClient, launch: Partial<CustomerLaunch> = {}, options: { preview?: boolean } = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  return render(
    <QueryClientProvider client={client}>
      <CustomerApp api={api} launch={{ menuId: 5, groupRef: null, page: null, ...launch }} botId={42} preview={options.preview} />
    </QueryClientProvider>,
  )
}
