import { QueryClient } from '@tanstack/react-query'
import { ApiError } from './client.ts'

type Options = {
  /** Retries of a failed request (5xx and network only). */
  retries?: number
}

/**
 * `networkMode: 'always'`: by default the library holds every request back while the browser says it is offline and reports
 * no error: a page would load for ever, an old one would not say so, and a press would be sent by itself later. Back online
 * the page is read again (this mode switches that off, so it is named).
 */
export function createQueryClient({ retries = 2 }: Options = {}): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        networkMode: 'always',
        refetchOnReconnect: true,
        // A 4xx answer will not change on retry (401 has already signed the admin out).
        retry: (failureCount, error) =>
          !(error instanceof ApiError && error.status < 500) && failureCount < retries,
      },
      mutations: { retry: false, networkMode: 'always' },
    },
  })
}
