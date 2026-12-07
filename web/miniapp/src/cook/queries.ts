import { keepPreviousData, useQuery } from '@tanstack/react-query'
import type * as T from '../api/types.ts'
import { useApi } from './routes.ts'

/** Live orders refresh every 10 seconds (step 5 decision 7). */
export const ORDERS_REFETCH_MS = 10_000

export const keys = {
  today: ['today'] as const,
  start: ['start'] as const,
  dishes: (archived: boolean) => ['dishes', archived] as const,
  dish: (id: number) => ['dish', id] as const,
  sets: (archived: boolean) => ['sets', archived] as const,
  set: (id: number) => ['set', id] as const,
  menus: ['menus'] as const,
  menu: (id: number) => ['menu', id] as const,
  orders: (menuId: number) => ['orders', menuId] as const,
  summary: (menuId: number) => ['summary', menuId] as const,
  receipts: (orderId: number) => ['receipts', orderId] as const,
  customers: ['customers'] as const,
  customerDebts: ['customers', 'debts'] as const,
  customerDebt: (id: number) => ['customer-debt', id] as const,
  statement: (id: number) => ['customer-statement', id] as const,
  addresses: (active: boolean) => ['addresses', active] as const,
  bonusRules: ['bonus-rules'] as const,
  groups: ['groups'] as const,
  groupLink: ['group-link'] as const,
  settings: ['settings'] as const,
  reports: (granularity: T.ReportGranularity, anchor: string | null) => ['reports', granularity, anchor] as const,
}

export function useToday(enabled = true) {
  const api = useApi()
  return useQuery({
    queryKey: keys.today,
    queryFn: ({ signal }) => api.get<T.Today>('/api/cook/today', signal),
    enabled,
    refetchInterval: ORDERS_REFETCH_MS,
    refetchIntervalInBackground: false,
  })
}

export function useStart() {
  const api = useApi()
  return useQuery({ queryKey: keys.start, queryFn: ({ signal }) => api.get<T.StartChecklist>('/api/cook/start', signal) })
}

export function useDishes(archived = false) {
  const api = useApi()
  return useQuery({
    queryKey: keys.dishes(archived),
    queryFn: ({ signal }) => api.get<T.Dish[]>(archived ? '/api/cook/dishes?archived=true' : '/api/cook/dishes', signal),
  })
}

export function useDish(id: number | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: keys.dish(id ?? 0),
    queryFn: ({ signal }) => api.get<T.Dish>(`/api/cook/dishes/${id}`, signal),
    enabled: id !== undefined,
  })
}

/** Step 17: the cook's sets (active, or the archive). */
export function useSets(archived = false, enabled = true) {
  const api = useApi()
  return useQuery({
    queryKey: keys.sets(archived),
    queryFn: ({ signal }) => api.get<T.DishSet[]>(archived ? '/api/cook/sets?archived=true' : '/api/cook/sets', signal),
    enabled,
  })
}

export function useSet(id: number | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: keys.set(id ?? 0),
    queryFn: ({ signal }) => api.get<T.DishSet>(`/api/cook/sets/${id}`, signal),
    enabled: id !== undefined,
  })
}

export function useMenus() {
  const api = useApi()
  return useQuery({ queryKey: keys.menus, queryFn: ({ signal }) => api.get<T.MenuListItem[]>('/api/cook/menus', signal) })
}

export function useMenu(id: number | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: keys.menu(id ?? 0),
    queryFn: ({ signal }) => api.get<T.Menu>(`/api/cook/menus/${id}`, signal),
    enabled: id !== undefined,
  })
}

export function useMenuOrders(menuId: number | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: keys.orders(menuId ?? 0),
    queryFn: ({ signal }) => api.get<T.MenuOrders>(`/api/cook/menus/${menuId}/orders`, signal),
    enabled: menuId !== undefined,
    refetchInterval: ORDERS_REFETCH_MS,
    refetchIntervalInBackground: false,
  })
}

export function useMenuSummary(menuId: number) {
  const api = useApi()
  return useQuery({
    queryKey: keys.summary(menuId),
    queryFn: ({ signal }) => api.get<T.MenuSummary>(`/api/cook/menus/${menuId}/summary`, signal),
  })
}

export function useCustomers() {
  const api = useApi()
  return useQuery({ queryKey: keys.customers, queryFn: ({ signal }) => api.get<T.Customer[]>('/api/cook/customers', signal) })
}

/** "Mijozlar va qarzlar": debtors first (`sort=debt`); `query` and `debtOnly` go to the server. */
export function useCustomerDebts(query: string, debtOnly: boolean) {
  const api = useApi()
  const params = new URLSearchParams({ sort: 'debt' })
  if (query.trim()) params.set('query', query.trim())
  if (debtOnly) params.set('debtOnly', 'true')
  return useQuery({
    queryKey: [...keys.customerDebts, query.trim(), debtOnly],
    queryFn: ({ signal }) => api.get<T.CookCustomerRow[]>(`/api/cook/customers?${params}`, signal),
    placeholderData: keepPreviousData,
  })
}

export function useCustomerDebt(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: keys.customerDebt(id),
    queryFn: ({ signal }) => api.get<T.CustomerDebtDetail>(`/api/cook/customers/${id}/debt`, signal),
  })
}

/** The statement text, fetched only when the cook asks to copy it. */
export function useStatement(id: number, enabled: boolean) {
  const api = useApi()
  return useQuery({
    queryKey: keys.statement(id),
    queryFn: ({ signal }) => api.get<T.DebtStatement>(`/api/cook/customers/${id}/statement`, signal),
    enabled,
  })
}

export function useAddresses(active = true) {
  const api = useApi()
  return useQuery({
    queryKey: keys.addresses(active),
    queryFn: ({ signal }) => api.get<T.Address[]>(active ? '/api/cook/addresses' : '/api/cook/addresses?active=false', signal),
  })
}

/** A customer's personal addresses (the cook sees them; adds them only for a phone customer, plan decision 6). */
export function useCustomerAddresses(customerId: number | null) {
  const api = useApi()
  return useQuery({
    queryKey: ['customer-addresses', customerId],
    queryFn: ({ signal }) => api.get<T.PersonalAddress[]>(`/api/cook/customers/${customerId}/addresses`, signal),
    enabled: customerId !== null,
  })
}

export function useBonusRules() {
  const api = useApi()
  return useQuery({ queryKey: keys.bonusRules, queryFn: ({ signal }) => api.get<T.BonusRule[]>('/api/cook/bonus-rules', signal) })
}

export function useGroups() {
  const api = useApi()
  return useQuery({ queryKey: keys.groups, queryFn: ({ signal }) => api.get<T.Group[]>('/api/cook/groups', signal) })
}

/** `enabled` false: not even asked for (an admin acting as the cook may not have it). */
export function useGroupLink(enabled = true) {
  const api = useApi()
  return useQuery({ queryKey: keys.groupLink, queryFn: ({ signal }) => api.get<{ link: string }>('/api/cook/group-link', signal), enabled })
}

export function useSettings() {
  const api = useApi()
  return useQuery({ queryKey: keys.settings, queryFn: ({ signal }) => api.get<T.CookSettings>('/api/cook/settings', signal) })
}

export { useSave } from '../api/useSave.ts'

/** The cook's report: `anchor` (a date in the picked period) null is today's period. */
export function reportsPath(granularity: T.ReportGranularity, anchor: string | null): string {
  return `/api/cook/reports?granularity=${granularity}${anchor ? `&anchor=${anchor}` : ''}`
}

/** Step 12 "Hisobotlar": the previous answer stays on screen while another period loads. */
export function useReports(granularity: T.ReportGranularity, anchor: string | null) {
  const api = useApi()
  return useQuery({
    queryKey: keys.reports(granularity, anchor),
    queryFn: ({ signal }) => api.get<T.CookReport>(reportsPath(granularity, anchor), signal),
    placeholderData: keepPreviousData,
  })
}

/** Step 16: an order's card receipts, newest first, and the card they are checked against. */
export function useReceipts(orderId: number) {
  const api = useApi()
  return useQuery({
    queryKey: keys.receipts(orderId),
    queryFn: ({ signal }) => api.get<T.CookReceipts>(`/api/cook/orders/${orderId}/receipts`, signal),
  })
}
