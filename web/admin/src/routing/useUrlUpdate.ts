import { useCallback } from 'react'
import { useSearchParams } from 'react-router'

/** `null`, `undefined` and `''` remove a param. */
export type UrlChanges = Record<string, string | number | null | undefined>

/** A list's filters live in the query string: back, reload and a copied link keep them. */
export function useUrlUpdate() {
  const [params, setParams] = useSearchParams()

  /** `replace` for typing: a keystroke makes no history entry. */
  const update = useCallback(
    (changes: UrlChanges, options?: { replace?: boolean }) => {
      setParams(
        (previous) => {
          const next = new URLSearchParams(previous)
          for (const [key, value] of Object.entries(changes)) {
            if (value === null || value === undefined || value === '') next.delete(key)
            else next.set(key, String(value))
          }
          return next
        },
        { replace: options?.replace ?? false },
      )
    },
    [setParams],
  )

  return [params, update] as const
}
