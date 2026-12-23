import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import { queryKeys } from './queryKeys.ts'
import type { BotErrorsQuery, BotErrorsResponse, MonitoringResponse } from './types.ts'

export function botErrorsSearch(query: BotErrorsQuery): string {
  const params = new URLSearchParams()
  if (query.cookId !== undefined) params.set('cookId', String(query.cookId))
  if (query.errorCode !== undefined) params.set('errorCode', String(query.errorCode))
  if (query.from) params.set('from', query.from)
  if (query.to) params.set('to', query.to)
  if (query.page !== undefined && query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

/** `enabled` is false while the dates are a range the server would refuse. */
export function useBotErrors(query: BotErrorsQuery, { enabled = true }: { enabled?: boolean } = {}) {
  const api = useApi()
  const search = botErrorsSearch(query)
  return useQuery({
    queryKey: queryKeys.botErrorList(search),
    queryFn: ({ signal }) =>
      api.request<BotErrorsResponse>(search === '' ? '/api/admin/bot-errors' : `/api/admin/bot-errors?${search}`, { signal }),
    enabled,
    placeholderData: keepPreviousData,
  })
}

export function useMonitoring() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.monitoring,
    queryFn: ({ signal }) => api.request<MonitoringResponse>('/api/admin/monitoring', { signal }),
    refetchInterval: 60_000,
  })
}
