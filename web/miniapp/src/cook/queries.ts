import { keepPreviousData, useQuery } from '@tanstack/react-query'
import type * as Api from '../api/contract.generated.ts'
import type * as T from '../api/types.ts'
import { useApi } from './routes.ts'

/** Live orders refresh every 10 seconds (step 5 decision 7). */
export const ORDERS_REFETCH_MS = 10_000

/** Until every group post of an open menu is out or refused. */
const POSTS_REFETCH_MS = 5_000

export const keys = {
  today: ['today'] as const,
  start: ['start'] as const,
  dishes: (archived: boolean) => ['dishes', archived] as const,
  dish: (id: number) => ['dish', id] as const,
  sets: (archived: boolean) => ['sets', archived] as const,
  set: (id: number) => ['set', id] as const,
  bonuses: (archived: boolean) => ['bonuses', archived] as const,
  bonus: (id: number) => ['bonus', id] as const,
  bonusDefaults: (date: string) => ['bonuses', 'defaults', date] as const,
  menus: ['menus'] as const,
  menu: (id: number) => ['menu', id] as const,
  orders: (menuId: number) => ['orders', menuId] as const,
  summary: (menuId: number) => ['summary', menuId] as const,
  receipts: (orderId: number) => ['receipts', orderId] as const,
  customers: ['customers'] as const,
  customerDebts: ['customers', 'debts'] as const,
  customerDebt: (id: number) => ['customer-debt', id] as const,
  addresses: (active: boolean) => ['addresses', active] as const,
  delivery: ['delivery'] as const,
  site: ['site'] as const,
  siteName: (name: string) => ['site', 'name', name] as const,
  groups: ['groups'] as const,
  groupLink: ['group-link'] as const,
  settings: ['settings'] as const,
  reports: (granularity: T.ReportGranularity, anchor: string | null) => ['reports', granularity, anchor] as const,
}

export function useToday() {
  const api = useApi()
  return useQuery({
    queryKey: keys.today,
    // An API older than this Mini App (mid-deploy) sends no other days: show none rather than crash.
    queryFn: async ({ signal }) => {
      const today = await api.get<T.Today>('/api/cook/today', signal)
      return { ...today, upcoming: today.upcoming ?? [], stillOpen: today.stillOpen ?? [] }
    },
    refetchInterval: ORDERS_REFETCH_MS,
    refetchIntervalInBackground: false,
  })
}

export function useStart() {
  const api = useApi()
  return useQuery({ queryKey: keys.start, queryFn: ({ signal }) => api.get<T.StartChecklist>('/api/cook/start', signal) })
}

export function useDishes(archived = false, enabled = true) {
  const api = useApi()
  return useQuery({
    queryKey: keys.dishes(archived),
    queryFn: ({ signal }) => api.get<T.Dish[]>(archived ? '/api/cook/dishes?archived=true' : '/api/cook/dishes', signal),
    enabled,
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

/**
 * Cook bonuses (2026-12-16): the catalog (active, or the archive). `quiet`: a failure reads as no bonuses, so the menu
 * form stays as it was before bonuses when the API has none (mid-deploy) or the call fails.
 */
export function useBonuses(archived = false, enabled = true, quiet = false) {
  const api = useApi()
  return useQuery({
    queryKey: [...keys.bonuses(archived), quiet] as const,
    queryFn: async ({ signal }) => {
      try {
        return await api.get<T.Bonus[]>(archived ? '/api/cook/bonuses?archived=true' : '/api/cook/bonuses', signal)
      } catch (error) {
        if (quiet) return []
        throw error
      }
    },
    enabled,
  })
}

export function useBonus(id: number | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: keys.bonus(id ?? 0),
    queryFn: ({ signal }) => api.get<T.Bonus>(`/api/cook/bonuses/${id}`, signal),
    enabled: id !== undefined,
  })
}

/**
 * The last menu before `date`: each dish's and set's bonuses, for a newly ticked row. A failure stays a failure: the
 * form then sends no `bonusIds` for rows the cook did not touch, and the API fills them from the last menu itself.
 */
export function useBonusDefaults(date: string, enabled: boolean) {
  const api = useApi()
  return useQuery({
    queryKey: keys.bonusDefaults(date),
    queryFn: ({ signal }) => api.get<T.BonusDefaults>(`/api/cook/bonus-defaults?date=${date}`, signal),
    enabled,
  })
}

export function useMenus() {
  const api = useApi()
  return useQuery({ queryKey: keys.menus, queryFn: ({ signal }) => api.get<T.MenuListItem[]>('/api/cook/menus', signal) })
}

/**
 * Read again while the menu is open: the deadline closes it under the cook's eyes. More often while a post waits: the
 * publish answers before the bot has sent anything to the groups.
 */
export function useMenu(id: number | undefined) {
  const api = useApi()
  return useQuery({
    queryKey: keys.menu(id ?? 0),
    queryFn: ({ signal }) => api.get<T.Menu>(`/api/cook/menus/${id}`, signal),
    enabled: id !== undefined,
    refetchInterval: ({ state: { data } }) =>
      data?.status === 'open' && (data.posts.some((post) => post.status === 'pending') ? POSTS_REFETCH_MS : ORDERS_REFETCH_MS),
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

/** Read again while the menu is open: an old list must not be taken for the final one. */
export function useMenuSummary(menuId: number) {
  const api = useApi()
  return useQuery({
    queryKey: keys.summary(menuId),
    queryFn: ({ signal }) => api.get<T.MenuSummary>(`/api/cook/menus/${menuId}/summary`, signal),
    refetchInterval: ({ state: { data } }) => data?.status === 'open' && ORDERS_REFETCH_MS,
  })
}

/** "Saytim": the cook's public site (21-qadam). `hostSuffix` null: this server has no sites. */
export function useSite() {
  const api = useApi()
  return useQuery({ queryKey: keys.site, queryFn: ({ signal }) => api.get<T.CookSite>('/api/cook/site', signal) })
}

/** Whether a site's name can be taken. A failure says nothing: the save checks the name again. */
export function useSiteName(name: string, enabled: boolean) {
  const api = useApi()
  return useQuery({
    queryKey: keys.siteName(name),
    queryFn: ({ signal }) => api.get<T.SiteName>(`/api/cook/site/slug?value=${encodeURIComponent(name)}`, signal),
    enabled,
  })
}

export function useCustomers() {
  const api = useApi()
  return useQuery({ queryKey: keys.customers, queryFn: ({ signal }) => api.get<T.Customer[]>('/api/cook/customers', signal) })
}

/** "Mijozlar": the biggest unpaid sum first (`sort=debt`); `query` goes to the server, the filter chips work on the answer. */
export function useCustomerDebts(query: string) {
  const api = useApi()
  const params = new URLSearchParams({ sort: 'debt' })
  if (query.trim()) params.set('query', query.trim())
  return useQuery({
    queryKey: [...keys.customerDebts, query.trim()],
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

/** Step 19: the cook's delivery terms (the same for every address). */
export function useDeliveryTerms() {
  const api = useApi()
  return useQuery({ queryKey: keys.delivery, queryFn: ({ signal }) => api.get<T.DeliveryTerms>('/api/cook/delivery', signal) })
}

export function useGroups(enabled = true) {
  const api = useApi()
  return useQuery({ queryKey: keys.groups, queryFn: ({ signal }) => api.get<T.Group[]>('/api/cook/groups', signal), enabled })
}

/** `enabled` false: not even asked for (an admin acting as the cook may not have it). */
export function useGroupLink(enabled = true) {
  const api = useApi()
  return useQuery({ queryKey: keys.groupLink, queryFn: ({ signal }) => api.get<Api.GroupLinkResponse>('/api/cook/group-link', signal), enabled })
}

export function useSettings() {
  const api = useApi()
  return useQuery({ queryKey: keys.settings, queryFn: ({ signal }) => api.get<T.CookSettings>('/api/cook/settings', signal) })
}

export { lastError, useSave } from '../api/useSave.ts'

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
