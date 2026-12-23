import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import type * as C from '../api/customerTypes.ts'
import { useCustomerSession } from './routes.ts'

/** Polling while the phone contact travels Telegram → bot webhook → server (tests shorten it). */
export const timing = { phonePollMs: 1_500, phoneTimeoutMs: 30_000 }

export const ORDERS_PAGE = 20

/** How often an order with a receipt waiting for the cook is read again. */
export const RECEIPT_REFETCH_MS = 15_000

export const customerKeys = {
  me: ['customer', 'me'] as const,
  menu: (id: number | 'today') => ['customer', 'menu', id] as const,
  menus: ['customer', 'menu'] as const,
  menuDays: ['customer', 'menu', 'available'] as const,
  dishes: ['customer', 'dishes'] as const,
  order: (id: number) => ['customer', 'order', id] as const,
  orders: ['customer', 'orders'] as const,
  balance: ['customer', 'balance'] as const,
  addresses: (group: string) => ['customer', 'addresses', group] as const,
  allAddresses: ['customer', 'addresses'] as const,
}

export function useMe(refetchInterval: number | false = false) {
  const { api } = useCustomerSession()
  return useQuery({ queryKey: customerKeys.me, queryFn: ({ signal }) => api.get<C.CustomerMe>('/api/customer/me', signal), refetchInterval })
}

/** A menu by id, or today's menu (404 `no_menu_today` when there is none). */
export function useCustomerMenu(menuId: number | null | undefined, enabled = true) {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.menu(menuId ?? 'today'),
    queryFn: ({ signal }) => api.get<C.CustomerMenu>(menuId ? `/api/customer/menus/${menuId}` : '/api/customer/menus/today', signal),
    refetchInterval: 30_000,
    enabled,
  })
}

/**
 * The day chips: published menus from today on (and an earlier one still taking orders), with the server's Tashkent
 * date. Under `menus`, so whatever refreshes the menus after an order refreshes the check marks too.
 */
export function useMenuDays() {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.menuDays,
    queryFn: ({ signal }) => api.get<C.CustomerMenuDays>('/api/customer/menus/available', signal),
    refetchInterval: 60_000,
  })
}

/** "Barcha taomlar": the cook's active dishes, read-only. */
export function useCatalogDishes() {
  const { api } = useCustomerSession()
  return useQuery({ queryKey: customerKeys.dishes, queryFn: ({ signal }) => api.get<C.CustomerDish[]>('/api/customer/dishes', signal) })
}

export function useCustomerOrder(id: number | null | undefined) {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.order(id ?? 0),
    queryFn: ({ signal }) => api.get<C.CustomerOrder>(`/api/customer/orders/${id}`, signal),
    enabled: id !== null && id !== undefined,
    // A receipt waiting for the cook: the decision shows up on its own, not only after reopening the order.
    refetchInterval: (query) => (query.state.data?.receipts?.[0]?.status === 'pending' ? RECEIPT_REFETCH_MS : false),
    refetchIntervalInBackground: false,
  })
}

export function useCustomerOrders(enabled: boolean) {
  const { api } = useCustomerSession()
  return useInfiniteQuery({
    queryKey: customerKeys.orders,
    initialPageParam: null as number | null,
    queryFn: ({ pageParam, signal }) =>
      api.get<C.CustomerOrdersPage>(`/api/customer/orders?limit=${ORDERS_PAGE}${pageParam ? `&before=${pageParam}` : ''}`, signal),
    getNextPageParam: (page) => page.nextBefore,
    enabled,
  })
}

export function useBalance(enabled: boolean) {
  const { api } = useCustomerSession()
  return useQuery({ queryKey: customerKeys.balance, queryFn: ({ signal }) => api.get<C.CustomerBalance>('/api/customer/balance', signal), enabled })
}

/**
 * The addresses the customer may order to: their own personal ones, their default, and the shared addresses linked to
 * the group they came from (signed ref). The cook's whole list of shared addresses is never shown.
 */
export function useCustomerAddresses(groupRef: string | null, enabled = true) {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.addresses(groupRef ?? ''),
    queryFn: ({ signal }) =>
      api.get<C.CustomerAddress[]>(groupRef ? `/api/customer/addresses?group=${encodeURIComponent(groupRef)}` : '/api/customer/addresses', signal),
    enabled,
  })
}
