import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useApi } from './apiContext.ts'
import type * as Api from './contract.generated.ts'
import { queryKeys } from './queryKeys.ts'
import type {
  ActiveInvitesResponse,
  AdminUser,
  AdminUsersResponse,
  InviteResponse,
  MessageTemplate,
  MessageTemplateRequest,
  MessageTemplatesResponse,
  PlatformSettings,
  TemplateLang,
} from './types.ts'

export function usePlatformSettings() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.platformSettings,
    queryFn: ({ signal }) => api.request<PlatformSettings>('/api/admin/settings', { signal }),
  })
}

export function useSavePlatformSettings() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (body: PlatformSettings) => api.request<PlatformSettings>('/api/admin/settings', { method: 'PUT', body }),
    onSuccess: (saved) => queryClient.setQueryData(queryKeys.platformSettings, saved),
  })
}

export function useAdminUsers() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.admins,
    queryFn: ({ signal }) => api.request<AdminUsersResponse>('/api/admin/admins', { signal }).then((list) => list.items),
  })
}

export function useChangeAdminRole() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: ({ id, role }: { id: number; role: AdminUser['role'] }) =>
      api.request<void>(`/api/admin/admins/${id}`, { method: 'PUT', body: { role } satisfies Api.AdminRoleRequest }),
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.admins }),
  })
}

export function useRemoveAdmin() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (id: number) => api.request<void>(`/api/admin/admins/${id}/remove`, { method: 'POST' }),
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.admins }),
  })
}

/** A one-time link that makes whoever opens it a support admin. */
export function useCreateAdminInvite() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: () => api.request<InviteResponse>('/api/admin/invites', { method: 'POST', body: { type: 'admin' } satisfies Api.CreateInviteRequest }),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: queryKeys.invites }),
  })
}

/** Unused, unexpired invites of both types, newest first. */
export function useActiveInvites() {
  const api = useApi()
  return useQuery({
    queryKey: queryKeys.invites,
    queryFn: ({ signal }) => api.request<ActiveInvitesResponse>('/api/admin/invites', { signal }).then((list) => list.items),
  })
}

export function useRevokeInvite() {
  const api = useApi()
  const queryClient = useQueryClient()
  return useMutation({
    mutationFn: (id: number) => api.request<void>(`/api/admin/invites/${id}`, { method: 'DELETE' }),
    onSettled: () => void queryClient.invalidateQueries({ queryKey: queryKeys.invites }),
  })
}

export function useTemplates(prefix: string, lang: TemplateLang) {
  const api = useApi()
  const params = new URLSearchParams({ lang })
  if (prefix !== '') params.set('prefix', prefix)
  return useQuery({
    queryKey: queryKeys.templateList(prefix, lang),
    queryFn: ({ signal }) =>
      api.request<MessageTemplatesResponse>(`/api/admin/templates?${params.toString()}`, { signal }).then((list) => list.items),
  })
}

/** Every list that has the text gets the answer at once: a dialog opened before they are read again must not save the old text back. */
function useKeepTemplate() {
  const queryClient = useQueryClient()
  return (saved: MessageTemplate) => {
    queryClient.setQueriesData<MessageTemplate[]>({ queryKey: queryKeys.templates }, (items) =>
      items?.map((item) => (item.key === saved.key && item.lang === saved.lang ? saved : item)),
    )
    return saved
  }
}

export function useSaveTemplate() {
  const api = useApi()
  const queryClient = useQueryClient()
  const keep = useKeepTemplate()
  return useMutation({
    mutationFn: (body: MessageTemplateRequest) =>
      api.request<MessageTemplate>('/api/admin/templates', { method: 'PUT', body }).then(keep),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: queryKeys.templates }),
  })
}

export function useResetTemplate() {
  const api = useApi()
  const queryClient = useQueryClient()
  const keep = useKeepTemplate()
  return useMutation({
    mutationFn: (body: Pick<MessageTemplateRequest, 'key' | 'lang'>) =>
      api.request<MessageTemplate>('/api/admin/templates/reset', { method: 'POST', body }).then(keep),
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: queryKeys.templates }),
  })
}
