import { useApi } from './apiContext.ts'

export const MIN_REASON_LENGTH = 3
export const MAX_REASON_LENGTH = 500

export type ImpersonationRequest = { reason: string; write: boolean }

export type ImpersonationResponse = { url: string; expiresAt: string }

/**
 * "Oshpaz nomidan kirish": the session is started on the server (one-time code, audited), then the Mini App opens in
 * a new tab. As with Hangfire the tab is opened inside the click, before the request, so pop-up blockers allow it;
 * it is pointed at the returned URL afterwards and closed if the request fails.
 */
export function useStartImpersonation(cookId: number) {
  const api = useApi()
  return async (body: ImpersonationRequest) => {
    const tab = window.open('about:blank', '_blank')
    if (tab) tab.opener = null
    try {
      const response = await api.request<ImpersonationResponse>(`/api/admin/cooks/${cookId}/impersonation`, {
        method: 'POST',
        body,
      })
      if (tab) {
        tab.location.href = response.url
      } else {
        window.open(response.url, '_blank', 'noopener')
      }
    } catch (error) {
      tab?.close()
      throw error
    }
  }
}
