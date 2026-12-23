import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import { queryKeys } from './queryKeys.ts'
import type { AuditQuery, AuditResponse } from './types.ts'

export function auditSearch(query: AuditQuery): string {
  const params = new URLSearchParams()
  if (query.cookId !== undefined) params.set('cookId', String(query.cookId))
  if (query.action) params.set('action', query.action)
  if (query.from) params.set('from', query.from)
  if (query.to) params.set('to', query.to)
  if (query.page !== undefined && query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

/** `enabled` is false while the dates are a range the server would refuse. */
export function useAudit(query: AuditQuery, { enabled = true }: { enabled?: boolean } = {}) {
  const api = useApi()
  const search = auditSearch(query)
  return useQuery({
    queryKey: queryKeys.auditList(search),
    queryFn: ({ signal }) =>
      api.request<AuditResponse>(search === '' ? '/api/admin/audit' : `/api/admin/audit?${search}`, { signal }),
    enabled,
    placeholderData: keepPreviousData,
  })
}
