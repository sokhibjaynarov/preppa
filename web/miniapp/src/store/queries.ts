import { useQueries, useQuery } from '@tanstack/react-query'
import type * as Api from '../api/contract.generated.ts'
import { createHeaderClient } from '../api/client.ts'
import { isGone } from '../ui/helpers.ts'

const api = createHeaderClient({})

/** What is left and what is still open changes while the page is read. The server gives the same answer for 15 s anyway. */
const fresh = { refetchInterval: 60_000 }

const menuQuery = (id: number) => ({ queryKey: ['menu', id], queryFn: () => api.get<Api.StoreMenuResponse>(`/api/store/menus/${id}`), ...fresh })

export const useStore = () => useQuery({ queryKey: ['store'], queryFn: () => api.get<Api.StoreResponse>('/api/store'), ...fresh })

export const useDishes = () => useQuery({ queryKey: ['dishes'], queryFn: () => api.get<Api.StoreDish[]>('/api/store/dishes') })

export const useMenu = (id: number | null) => useQuery({ ...menuQuery(id ?? 0), enabled: id !== null })

/** The menus of the days that take orders, to tell where a dish can be ordered. */
export function useOpenMenus(days: Api.StoreDay[]) {
  const answers = useQueries({ queries: days.filter((day) => day.acceptingOrders).map((day) => menuQuery(day.id)) })
  return {
    menus: answers.flatMap((answer) => (answer.data && !isGone(answer.error) ? [answer.data] : [])),
    pending: answers.some((answer) => answer.isPending),
  }
}
