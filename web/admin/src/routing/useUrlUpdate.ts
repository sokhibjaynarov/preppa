import { useCallback } from 'react'
import { useLocation, useSearchParams } from 'react-router'

/** `null`, `undefined` and `''` remove a param. */
export type UrlChanges = Record<string, string | number | null | undefined>

/** A list's filters live in the query string: back, reload and a copied link keep them. */
export function useUrlUpdate() {
  const { pathname } = useLocation()
  const [params, setParams] = useSearchParams()

  /** `replace` for typing: a keystroke makes no history entry. */
  const update = useCallback(
    (changes: UrlChanges, options?: { replace?: boolean }) => {
      // A page that was left stays on screen while the next one loads: a filter typed there must not call the admin back.
      if (window.location.pathname !== pathname) return
      // The address itself, not `params`: they are as old as the last drawing, and of two quick changes one would be lost.
      const next = new URLSearchParams(window.location.search)
      for (const [key, value] of Object.entries(changes)) {
        if (value === null || value === undefined || value === '') next.delete(key)
        else next.set(key, String(value))
      }
      setParams(next, { replace: options?.replace ?? false })
    },
    [pathname, setParams],
  )

  return [params, update] as const
}
