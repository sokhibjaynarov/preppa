import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import { queryKeys } from './queryKeys.ts'
import type { Broadcast, BroadcastRequest, BroadcastSaved } from './types.ts'

const POLL_MS = 5_000

/**
 * The last 50 broadcasts with results; refetched while one is still sending. A draft's `recipientCount` is counted when
 * the list is read: a question that names it asks for the list again (`refetchOnMount: 'always'`).
 */
export function useBroadcasts({ refetchOnMount = true }: { refetchOnMount?: true | 'always' } = {}) {
  const api = useApi()
  return useQuery({
    refetchOnMount,
    queryKey: queryKeys.broadcasts,
    queryFn: ({ signal }) => api.request<Broadcast[]>('/api/admin/broadcasts', { signal }),
    refetchInterval: (query) => (query.state.data?.some((item) => item.status === 'sending') ? POLL_MS : false),
  })
}

/** Creates the draft, or edits it when `id` is given (a changed text must be tested again). */
export function useSaveBroadcast() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: async ({ id, ...body }: BroadcastRequest & { id: number | null }) => {
      if (id === null) return api.request<BroadcastSaved>('/api/admin/broadcasts', { method: 'POST', body })
      const saved = await api.request<BroadcastSaved>(`/api/admin/broadcasts/${id}`, { method: 'PUT', body })
      // At once, not after the list is read again: "Davom ettirish" opens the row, and the old text would be saved back.
      queryClient.setQueryData<Broadcast[]>(queryKeys.broadcasts, (items) =>
        items?.map((item) => (item.id === id ? { ...item, ...body, recipientCount: saved.recipientCount, tested: false } : item)),
      )
      return saved
    },
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.broadcasts }),
  })
}

/** The draft's text goes to the owner's own Telegram chat. */
export function useTestBroadcast() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (id: number) => api.request<void>(`/api/admin/broadcasts/${id}/test`, { method: 'POST' }),
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.broadcasts }),
  })
}

export function useSendBroadcast() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (id: number) => api.request<BroadcastSaved>(`/api/admin/broadcasts/${id}/send`, { method: 'POST' }),
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.broadcasts }),
  })
}
