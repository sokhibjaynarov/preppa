import { QueryClient } from '@tanstack/react-query'
import { ApiError } from './client.ts'

/**
 * The cache behind the screens. `networkMode: 'always'`: by default the library holds every request back while the phone
 * says it is offline and reports no error, so nothing on the screen would say that it is old, and a tap would wait without
 * a word and be sent by itself later, even from a screen the person has left. Here a request is tried, fails, and the
 * screen says so; back online the reads on the screen are made again (this mode switches that off, so it is named).
 */
export function createQueryClient(): QueryClient {
  return new QueryClient({
    defaultOptions: {
      queries: {
        staleTime: 5_000,
        networkMode: 'always',
        refetchOnReconnect: true,
        // A refusal (4xx) is the same the next time: a cancelled menu says so at once.
        retry: (count, error) => !(error instanceof ApiError && error.status < 500) && count < 3,
      },
      mutations: { networkMode: 'always' },
    },
  })
}
