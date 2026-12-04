import { useQuery } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import { queryKeys } from './queryKeys.ts'
import type { DashboardResponse } from './types.ts'

export function useDashboard() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.dashboard,
    queryFn: ({ signal }) => api.request<DashboardResponse>('/api/admin/dashboard', { signal }),
  })
}
