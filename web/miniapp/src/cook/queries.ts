import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef } from 'react'
import type * as T from '../api/types.ts'
import { useApi } from './routes.ts'

/** Live orders refresh every 10 seconds (step 5 decision 7). */
export const ORDERS_REFETCH_MS = 10_000

export const keys = {
  today: ['today'] as const,
  start: ['start'] as const,
  dishes: (archived: boolean) => ['dishes', archived] as const,
  dish: (id: number) => ['dish', id] as const,
  menus: ['menus'] as const,
  menu: (id: number) => ['menu', id] as const,
  orders: (menuId: number) => ['orders', menuId] as const,
  customers: ['customers'] as const,
  offices: (active: boolean) => ['offices', active] as const,
  bonusRules: ['bonus-rules'] as const,
  groups: ['groups'] as const,
  groupLink: ['group-link'] as const,
  settings: ['settings'] as const,
}

export function useToday(enabled = true) {
  const api = useApi()
  return useQuery({ queryKey: keys.today, queryFn: ({ signal }) => api.get<T.Today>('/api/cook/today', signal), enabled })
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

export function useMenus() {
  const api = useApi()
  return useQuery({ queryKey: keys.menus, queryFn: ({ signal }) => api.get<T.Menu[]>('/api/cook/menus', signal) })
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
  })
}

export function useCustomers() {
  const api = useApi()
  return useQuery({ queryKey: keys.customers, queryFn: ({ signal }) => api.get<T.Customer[]>('/api/cook/customers', signal) })
}

export function useOffices(active = true) {
  const api = useApi()
  return useQuery({
    queryKey: keys.offices(active),
    queryFn: ({ signal }) => api.get<T.Office[]>(active ? '/api/cook/offices' : '/api/cook/offices?active=false', signal),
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

export function useGroupLink() {
  const api = useApi()
  return useQuery({ queryKey: keys.groupLink, queryFn: ({ signal }) => api.get<{ link: string }>('/api/cook/group-link', signal) })
}

export function useSettings() {
  const api = useApi()
  return useQuery({ queryKey: keys.settings, queryFn: ({ signal }) => api.get<T.CookSettings>('/api/cook/settings', signal) })
}

/**
 * A mutation that refreshes the given cached queries when it succeeds. `mutate` is ignored while this save is in
 * flight: a double tap (two taps before React re-renders the button as busy, or Telegram's MainButton) must not
 * create a dish, office, rule or order twice.
 */
export function useSave<TInput, TResult>(
  send: (input: TInput) => Promise<TResult>,
  invalidate: readonly (readonly unknown[])[],
  onSuccess?: (result: TResult) => void,
) {
  const client = useQueryClient()
  const inFlight = useRef(false)
  const mutation = useMutation({
    mutationFn: send,
    onSuccess: async (result) => {
      await Promise.all(invalidate.map((queryKey) => client.invalidateQueries({ queryKey })))
      onSuccess?.(result)
    },
  })

  const mutate = (input: TInput) => {
    if (inFlight.current) return
    inFlight.current = true
    mutation.mutate(input, {
      onSettled: () => {
        inFlight.current = false
      },
    })
  }

  return { ...mutation, mutate }
}
