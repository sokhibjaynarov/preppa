import { QueryClient } from '@tanstack/react-query'
import { ApiError } from './client.ts'

type Options = {
  /** Retries of a failed request (5xx and network only). */
  retries?: number
}

export function createQueryClient({ retries = 2 }: Options = {}): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 30_000,
        // A 4xx answer will not change on retry (401 has already signed the admin out).
        retry: (failureCount, error) =>
          !(error instanceof ApiError && error.status < 500) && failureCount < retries,
      },
      mutations: { retry: false },
    },
  })
}
