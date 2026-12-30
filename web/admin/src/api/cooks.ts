import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import { ApiError } from './client.ts'
import type * as Api from './contract.generated.ts'
import { queryKeys } from './queryKeys.ts'
import type {
  CookActivityResponse,
  CookAddressesResponse,
  CookBotResponse,
  CookDetail,
  CookListQuery,
  CookListResponse,
  CookSite,
  CookSiteUpdate,
  CreateCookRequest,
  ExtendTrialRequest,
  HandoverLinkResponse,
  HandoverState,
  InviteResponse,
  Plan,
  UpdateCookRequest,
} from './types.ts'

/** The list query as a query string (also used by the CSV export). */
export function cookListSearch(query: CookListQuery): string {
  const params = new URLSearchParams()
  if (query.status) params.set('status', query.status)
  if (query.planId !== undefined) params.set('planId', String(query.planId))
  if (query.activity) params.set('activity', query.activity)
  if (query.source) params.set('source', query.source)
  if (query.q) params.set('q', query.q)
  if (query.sort) params.set('sort', query.sort)
  if (query.dir) params.set('dir', query.dir)
  return params.toString()
}

function withSearch(path: string, search: string): string {
  return search === '' ? path : `${path}?${search}`
}

export function useCooks(query: CookListQuery) {
  const api = useApi()
  const search = cookListSearch(query)
  return useQuery({
    queryKey: queryKeys.cookList(search),
    queryFn: ({ signal }) =>
      api.request<CookListResponse>(withSearch('/api/admin/cooks', search), { signal }),
    // Keep the rows on screen while a new filter loads.
    placeholderData: keepPreviousData,
  })
}

export function usePlans() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.plans,
    queryFn: ({ signal }) => api.request<Plan[]>('/api/admin/plans', { signal }),
  })
}

export function useCook(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.cook(id),
    queryFn: ({ signal }) => api.request<CookDetail>(`/api/admin/cooks/${id}`, { signal }),
  })
}

export function useCookActivity(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.cookActivity(id),
    queryFn: ({ signal }) =>
      api.request<CookActivityResponse>(`/api/admin/cooks/${id}/activity`, { signal }),
  })
}

export function useCookBot(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.cookBot(id),
    queryFn: ({ signal }) => api.request<CookBotResponse>(`/api/admin/cooks/${id}/bot`, { signal }),
  })
}

export function useCookAddresses(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.cookAddresses(id),
    queryFn: ({ signal }) => api.request<CookAddressesResponse>(`/api/admin/cooks/${id}/addresses`, { signal }),
  })
}

export function useCookSite(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.cookSite(id),
    queryFn: ({ signal }) => api.request<CookSite>(`/api/admin/cooks/${id}/site`, { signal }),
  })
}

/** Owner only: the site's name and whether it is on. Any failure reads the site again: it is no longer what was shown. */
export function useUpdateCookSite(id: number) {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: CookSiteUpdate) => api.request<CookSite>(`/api/admin/cooks/${id}/site`, { method: 'PUT', body }),
    onSuccess: (site) => queryClient.setQueryData(queryKeys.cookSite(id), site),
    onError: () => void queryClient.invalidateQueries({ queryKey: queryKeys.cookSite(id) }),
  })
}

/** Owner only: fetches the managed bot's current token from Telegram (202, no body) and reopens its webhook step. */
export function useRefreshBotToken(id: number) {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => api.request<void>(`/api/admin/cooks/${id}/bot/refresh-token`, { method: 'POST' }),
    onSuccess: () => queryClient.invalidateQueries({ queryKey: queryKeys.cookBot(id) }),
  })
}

/**
 * Owner only, "Botni uzish": a bot that is gone for good is taken off the cook, who gets a "create your bot" button
 * (204, no body). Refused when the bot works again (409 `bot_active`) or is off already (404): the tab refetches after
 * any failure, because an answer that was lost may belong to an unlink that went through.
 */
export function useUnlinkBot(id: number) {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (reason: string) =>
      api.request<void>(`/api/admin/cooks/${id}/bot/unlink`, { method: 'POST', body: { reason } satisfies Api.CookBlockRequest }),
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.cookBot(id) })
      void queryClient.invalidateQueries({ queryKey: queryKeys.cook(id) })
    },
    onError: () => void queryClient.invalidateQueries({ queryKey: queryKeys.cookBot(id) }),
  })
}

/**
 * Owner only, "Oshpaz yaratish": a cook with no owner and no bot (multipart, the photo optional). The card gets the
 * answer; the list refetches (the dashboard does not count such a cook).
 */
export function useCreateCook() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ clientRequestId, name, district, photo }: CreateCookRequest) => {
      const form = new FormData()
      form.append('clientRequestId', clientRequestId)
      form.append('name', name)
      form.append('district', district)
      if (photo) form.append('file', photo)
      return api.request<CookDetail>('/api/admin/cooks', { method: 'POST', body: form })
    },
    onSuccess: (detail) => {
      queryClient.setQueryData(queryKeys.cook(detail.id), detail)
      void queryClient.invalidateQueries({ queryKey: queryKeys.plans })
    },
    // After a failure too: the cook may be there, only the answer was lost.
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.cooks }),
  })
}

export function useCookHandover(id: number) {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.cookHandover(id),
    queryFn: ({ signal }) => api.request<HandoverState>(`/api/admin/cooks/${id}/handover`, { signal }),
  })
}

/**
 * Owner only: a new one-time `h_` link (7 days), replacing an open one. The link comes back here once; the card
 * keeps it in memory only, and the state refetches without it.
 */
export function useCreateHandover(id: number) {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (expectedPhone: string | null) =>
      api.request<HandoverLinkResponse>(`/api/admin/cooks/${id}/handover`, { method: 'POST', body: { expectedPhone } satisfies Api.CreateHandoverRequest }),
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.cookHandover(id) })
      void queryClient.invalidateQueries({ queryKey: queryKeys.invites })
    },
  })
}

/** Owner only: "Bekor qilish" deletes the open link (`DELETE /api/admin/invites/{id}`; a link used meanwhile is 404). */
export function useRevokeHandover(id: number) {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (inviteId: number) => api.request<void>(`/api/admin/invites/${inviteId}`, { method: 'DELETE' }),
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.cookHandover(id) })
      void queryClient.invalidateQueries({ queryKey: queryKeys.cook(id) })
      void queryClient.invalidateQueries({ queryKey: queryKeys.invites })
    },
  })
}

/** After a cook changes: the card gets the answer, the list and the dashboard refetch. */
function useCookSaved(id: number) {
  const queryClient = useQueryClient()
  return (detail: CookDetail) => {
    queryClient.setQueryData(queryKeys.cook(id), detail)
    void queryClient.invalidateQueries({ queryKey: queryKeys.cooks })
    // A plan's cook count changes with a cook's plan.
    void queryClient.invalidateQueries({ queryKey: queryKeys.plans })
    void queryClient.invalidateQueries({ queryKey: queryKeys.dashboard })
  }
}

/** A refused save: the card refetches, so it shows what the cook is now. */
function useRefreshOnConflict(id: number) {
  const queryClient = useQueryClient()
  return (error: unknown) => {
    if (error instanceof ApiError && error.status === 409) void queryClient.invalidateQueries({ queryKey: queryKeys.cook(id) })
  }
}

/**
 * After any failure of an action that turns the cook into something else (blocked, ownerless): the refusal means that
 * the card is older than the cook, and an answer that was lost may belong to an action that went through.
 */
function useRereadCook(id: number) {
  const queryClient = useQueryClient()
  return () => void queryClient.invalidateQueries({ queryKey: queryKeys.cook(id) })
}

export function useUpdateCook(id: number) {
  const api = useApi()
  const onSaved = useCookSaved(id)
  const onError = useRefreshOnConflict(id)
  return useMutation({
    mutationFn: (body: UpdateCookRequest) =>
      api.request<CookDetail>(`/api/admin/cooks/${id}`, { method: 'PUT', body }),
    onSuccess: onSaved,
    onError,
  })
}

export function useExtendTrial(id: number) {
  const api = useApi()
  const onSaved = useCookSaved(id)
  const onError = useRefreshOnConflict(id)
  return useMutation({
    mutationFn: (body: ExtendTrialRequest) =>
      api.request<CookDetail>(`/api/admin/cooks/${id}/extend-trial`, { method: 'POST', body }),
    onSuccess: onSaved,
    onError,
  })
}

/** Owner only: "Bloklash" (status → suspended) with a required reason; the answer is the updated card. */
export function useBlockCook(id: number) {
  const api = useApi()
  const onSaved = useCookSaved(id)
  const onError = useRereadCook(id)
  return useMutation({
    mutationFn: (reason: string) =>
      api.request<CookDetail>(`/api/admin/cooks/${id}/block`, { method: 'POST', body: { reason } satisfies Api.CookBlockRequest }),
    onSuccess: onSaved,
    onError,
  })
}

/**
 * Owner only: "Egasini bo'shatish" (cook handover PR3). The cook keeps its bot and data; its handover card opens again.
 */
export function useReleaseOwner(id: number) {
  const api = useApi()
  const queryClient = useQueryClient()
  const onSaved = useCookSaved(id)
  const onError = useRereadCook(id)
  return useMutation({
    mutationFn: (reason: string) =>
      api.request<CookDetail>(`/api/admin/cooks/${id}/release-owner`, { method: 'POST', body: { reason } satisfies Api.CookBlockRequest }),
    onSuccess: onSaved,
    onError,
    onSettled: () => {
      void queryClient.invalidateQueries({ queryKey: queryKeys.cookHandover(id) })
      // The site went off with its owner.
      void queryClient.invalidateQueries({ queryKey: queryKeys.cookSite(id) })
    },
  })
}

/** Owner only: "Blokdan chiqarish" restores the status from before the block. */
export function useUnblockCook(id: number) {
  const api = useApi()
  const onSaved = useCookSaved(id)
  const onError = useRereadCook(id)
  return useMutation({
    mutationFn: (reason: string) =>
      api.request<CookDetail>(`/api/admin/cooks/${id}/unblock`, { method: 'POST', body: { reason } satisfies Api.CookBlockRequest }),
    onSuccess: onSaved,
    onError,
  })
}

export function useCreateCookInvite() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () =>
      api.request<InviteResponse>('/api/admin/invites', { method: 'POST', body: { type: 'cook' } satisfies Api.CreateInviteRequest }),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: queryKeys.invites }),
  })
}

/** Downloads the filtered list as `oshpazlar.csv` (the server writes an audit row). */
export function useExportCooksCsv() {
  const api = useApi()
  return async (query: CookListQuery) => {
    const blob = await api.download(withSearch('/api/admin/cooks.csv', cookListSearch(query)))
    const url = URL.createObjectURL(blob)
    try {
      const anchor = document.createElement('a')
      anchor.href = url
      anchor.download = 'oshpazlar.csv'
      document.body.append(anchor)
      anchor.click()
      anchor.remove()
    } finally {
      URL.revokeObjectURL(url)
    }
  }
}
