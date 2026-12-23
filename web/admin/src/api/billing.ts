import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import type * as Api from './contract.generated.ts'
import { queryKeys } from './queryKeys.ts'
import type {
  BillingReportResponse,
  BillingSettings,
  CreatePlanRequest,
  InvoiceActionResponse,
  InvoiceListQuery,
  InvoiceListResponse,
  PaymentMethod,
  Plan,
  UpdatePlanRequest,
} from './types.ts'

export function invoiceListSearch(query: InvoiceListQuery): string {
  const params = new URLSearchParams()
  if (query.status) params.set('status', query.status)
  if (query.period) params.set('period', query.period)
  if (query.cookId !== undefined) params.set('cookId', String(query.cookId))
  if (query.page !== undefined && query.page > 1) params.set('page', String(query.page))
  return params.toString()
}

export function useInvoices(query: InvoiceListQuery) {
  const api = useApi()
  const search = invoiceListSearch(query)
  return useQuery({
    queryKey: queryKeys.invoiceList(search),
    queryFn: ({ signal }) =>
      api.request<InvoiceListResponse>(search === '' ? '/api/admin/invoices' : `/api/admin/invoices?${search}`, { signal }),
    placeholderData: keepPreviousData,
  })
}

/** Money or a cook's status changed: invoices, cooks, the dashboard and the report refetch. */
function useBillingChanged() {
  const queryClient = useQueryClient()
  return () => {
    for (const queryKey of [queryKeys.invoices, queryKeys.cooks, queryKeys.dashboard, queryKeys.billing]) {
      void queryClient.invalidateQueries({ queryKey })
    }
  }
}

export function useMarkInvoicePaid() {
  const api = useApi()
  const onChanged = useBillingChanged()
  return useMutation({
    mutationFn: ({ id, method }: { id: number; method: PaymentMethod }) =>
      api.request<InvoiceActionResponse>(`/api/admin/invoices/${id}/mark-paid`, { method: 'POST', body: { method } satisfies Api.MarkInvoicePaidRequest }),
    onSettled: onChanged,
  })
}

export function useCancelInvoice() {
  const api = useApi()
  const onChanged = useBillingChanged()
  return useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) =>
      api.request<InvoiceActionResponse>(`/api/admin/invoices/${id}/cancel`, { method: 'POST', body: { reason } satisfies Api.CancelInvoiceRequest }),
    onSettled: onChanged,
  })
}

export function useRemindInvoice() {
  const api = useApi()
  return useMutation({
    mutationFn: (id: number) =>
      api.request<InvoiceActionResponse>(`/api/admin/invoices/${id}/remind`, { method: 'POST' }),
  })
}

/** Plans changed: the plan list and the cook list (plan names) refetch. */
function usePlansChanged() {
  const queryClient = useQueryClient()
  return () => {
    void queryClient.invalidateQueries({ queryKey: queryKeys.plans })
    void queryClient.invalidateQueries({ queryKey: queryKeys.cooks })
  }
}

export function useSavePlan() {
  const api = useApi()
  const queryClient = useQueryClient()
  const onChanged = usePlansChanged()
  return useMutation({
    mutationFn: async ({ id, body }: { id: null; body: CreatePlanRequest } | { id: number; body: UpdatePlanRequest }) => {
      if (id === null) return api.request<Plan>('/api/admin/plans', { method: 'POST', body })
      const saved = await api.request<Plan>(`/api/admin/plans/${id}`, { method: 'PUT', body })
      // At once, not after the list is read again: the dialog opens from the row, and an old price would be saved back.
      queryClient.setQueryData<Plan[]>(queryKeys.plans, (plans) => plans?.map((plan) => (plan.id === id ? saved : plan)))
      return saved
    },
    onSuccess: onChanged,
  })
}

export function useBillingReport(months: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.billingReport(months),
    queryFn: ({ signal }) => api.request<BillingReportResponse>(`/api/admin/billing/report?months=${months}`, { signal }),
  })
}

export function useBillingSettings() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.billingSettings,
    queryFn: ({ signal }) => api.request<BillingSettings>('/api/admin/billing/settings', { signal }),
  })
}

export function useSaveBillingSettings() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: BillingSettings) =>
      api.request<BillingSettings>('/api/admin/billing/settings', { method: 'PUT', body }),
    onSuccess: (saved) => queryClient.setQueryData(queryKeys.billingSettings, saved),
  })
}
