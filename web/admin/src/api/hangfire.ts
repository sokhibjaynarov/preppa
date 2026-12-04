import { useApi } from './apiContext.ts'

export const HANGFIRE_PATH = '/api/admin/hangfire'

/**
 * Owner only: the API sets an HttpOnly Hangfire cookie (its own audience, never a bearer token), then the
 * dashboard opens in a new tab. The tab is opened inside the click, before the request, so pop-up blockers allow
 * it; it is pointed at the dashboard once the cookie is set, and closed if the request fails.
 */
export function useOpenHangfire() {
  const api = useApi()
  return async () => {
    const tab = window.open('about:blank', '_blank')
    if (tab) tab.opener = null
    try {
      await api.request<void>('/api/admin/hangfire-session', { method: 'POST' })
    } catch (error) {
      tab?.close()
      throw error
    }

    if (tab) {
      tab.location.href = HANGFIRE_PATH
    } else {
      window.open(HANGFIRE_PATH, '_blank', 'noopener')
    }
  }
}
