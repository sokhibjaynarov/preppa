import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { useMemo, useState } from 'react'
import { createCourierClient } from './courierApi.ts'
import { CourierPage } from './CourierPage.tsx'

/** The courier's page on its own: no Telegram sign-in, its own query cache. */
export function CourierApp({ token }: { token: string }) {
  const [queryClient] = useState(() => new QueryClient({ defaultOptions: { queries: { staleTime: 5_000 } } }))
  const api = useMemo(() => createCourierClient(token), [token])
  return (
    <QueryClientProvider client={queryClient}>
      <CourierPage api={api} />
    </QueryClientProvider>
  )
}
