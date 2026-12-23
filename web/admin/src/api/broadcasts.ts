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
    mutationFn: ({ id, ...body }: BroadcastRequest & { id: number | null }) =>
      id === null
        ? api.request<BroadcastSaved>('/api/admin/broadcasts', { method: 'POST', body })
        : api.request<BroadcastSaved>(`/api/admin/broadcasts/${id}`, { method: 'PUT', body }),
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
