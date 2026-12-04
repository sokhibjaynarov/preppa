import { useInfiniteQuery, useQuery } from '@tanstack/react-query'
import type * as C from '../api/customerTypes.ts'
import { useCustomerSession } from './routes.ts'

/** Polling while the phone contact travels Telegram → bot webhook → server (tests shorten it). */
export const timing = { phonePollMs: 1_500, phoneTimeoutMs: 30_000 }

export const ORDERS_PAGE = 20

export const customerKeys = {
  me: ['customer', 'me'] as const,
  menu: (id: number | 'today') => ['customer', 'menu', id] as const,
  menus: ['customer', 'menu'] as const,
  order: (id: number) => ['customer', 'order', id] as const,
  orders: ['customer', 'orders'] as const,
  balance: ['customer', 'balance'] as const,
  offices: (group: string) => ['customer', 'offices', group] as const,
}

export function useMe(refetchInterval: number | false = false) {
  const { api } = useCustomerSession()
  return useQuery({ queryKey: customerKeys.me, queryFn: ({ signal }) => api.get<C.CustomerMe>('/api/customer/me', signal), refetchInterval })
}

/** A menu by id, or today's menu (404 `no_menu_today` when there is none). */
export function useCustomerMenu(menuId: number | null | undefined) {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.menu(menuId ?? 'today'),
    queryFn: ({ signal }) => api.get<C.CustomerMenu>(menuId ? `/api/customer/menus/${menuId}` : '/api/customer/menus/today', signal),
    refetchInterval: 30_000,
  })
}

export function useCustomerOrder(id: number | null | undefined) {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.order(id ?? 0),
    queryFn: ({ signal }) => api.get<C.CustomerOrder>(`/api/customer/orders/${id}`, signal),
    enabled: id !== null && id !== undefined,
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

/** The offices linked to the group the customer came from; nothing without a group ref. */
export function useGroupOffices(groupRef: string | null) {
  const { api } = useCustomerSession()
  return useQuery({
    queryKey: customerKeys.offices(groupRef ?? ''),
    queryFn: ({ signal }) => api.get<C.CustomerOffice[]>(`/api/customer/offices?group=${encodeURIComponent(groupRef!)}`, signal),
    enabled: groupRef !== null,
  })
}
