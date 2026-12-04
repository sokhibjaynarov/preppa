import { useCallback, useMemo } from 'react'
import { useSearchParams } from 'react-router'
import {
  ACTIVITIES,
  COOK_SORTS,
  COOK_STATUSES,
  type Activity,
  type CookListQuery,
  type CookSort,
  type CookStatus,
} from '../../api/types.ts'

export type CookListParam = 'status' | 'planId' | 'activity' | 'source' | 'q' | 'sort' | 'dir'

function oneOf<T extends string>(values: readonly T[], value: string | null): T | undefined {
  return values.find((candidate) => candidate === value)
}

/**
 * The list's filters, search and sort live in the URL, so they survive a reload and the back
 * button. Unknown values are ignored instead of being sent to the server.
 */
export function useCookListParams() {
  const [params, setParams] = useSearchParams()

  const query = useMemo<CookListQuery>(() => {
    const planId = Number(params.get('planId'))
    const sort = oneOf<CookSort>(COOK_SORTS, params.get('sort'))
    return {
      status: oneOf<CookStatus>(COOK_STATUSES, params.get('status')),
      planId: Number.isSafeInteger(planId) && planId > 0 ? planId : undefined,
      activity: oneOf<Activity>(ACTIVITIES, params.get('activity')),
      source: params.get('source') || undefined,
      q: params.get('q')?.trim() || undefined,
      sort,
      dir: sort ? (params.get('dir') === 'desc' ? 'desc' : 'asc') : undefined,
    }
  }, [params])

  /** Sets (or with null/empty removes) params; a search keystroke replaces the history entry. */
  const update = useCallback(
    (changes: Partial<Record<CookListParam, string | null>>, options?: { replace?: boolean }) => {
      setParams(
        (previous) => {
          const next = new URLSearchParams(previous)
          for (const [key, value] of Object.entries(changes)) {
            if (value === null || value === undefined || value === '') next.delete(key)
            else next.set(key, value)
          }
          return next
        },
        { replace: options?.replace ?? false },
      )
    },
    [setParams],
  )

  const clear = useCallback(() => {
    update({ status: null, planId: null, activity: null, source: null, q: null })
  }, [update])

  const hasFilters =
    query.status !== undefined ||
    query.planId !== undefined ||
    query.activity !== undefined ||
    query.source !== undefined ||
    query.q !== undefined

  return { query, update, clear, hasFilters }
}
