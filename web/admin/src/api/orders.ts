import { keepPreviousData, useQuery } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import { queryKeys } from './queryKeys.ts'
import type { AdminOrdersQuery, AdminOrdersResponse } from './types.ts'

export function ordersSearch(query: AdminOrdersQuery): string {
  const params = new URLSearchParams()
  params.set('from', query.from)
  params.set('to', query.to)
  if (query.cookId !== undefined) params.set('cookId', String(query.cookId))
  if (query.status) params.set('status', query.status)
  if (query.paid) params.set('paid', query.paid)
  if (query.addressKind) params.set('addressKind', query.addressKind)
  if (query.page !== undefined && query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

/** `enabled` is false while the dates are a range the server would refuse. */
export function useAdminOrders(query: AdminOrdersQuery, { enabled = true }: { enabled?: boolean } = {}) {
  const api = useApi()
  const search = ordersSearch(query)
  return useQuery({
    queryKey: queryKeys.orderList(search),
    queryFn: ({ signal }) => api.request<AdminOrdersResponse>(`/api/admin/orders?${search}`, { signal }),
    enabled,
    placeholderData: keepPreviousData,
  })
}
