import { useCallback, useMemo } from 'react'
import {
  ACTIVITIES,
  COOK_SORTS,
  COOK_STATUSES,
  type Activity,
  type CookListQuery,
  type CookSort,
  type CookStatus,
} from '../../api/types.ts'
import { useUrlUpdate } from '../../routing/useUrlUpdate.ts'
import { urlChoice, urlNumber } from '../../routing/urlValues.ts'

export type CookListParam = 'status' | 'planId' | 'activity' | 'source' | 'q' | 'sort' | 'dir'

/**
 * The list's filters, search and sort live in the URL, so they survive a reload and the back
 * button. Unknown values are ignored instead of being sent to the server.
 */
export function useCookListParams() {
  const [params, update] = useUrlUpdate()

  const query = useMemo<CookListQuery>(() => {
    const sort = urlChoice<CookSort>(COOK_SORTS, params.get('sort'))
    return {
      status: urlChoice<CookStatus>(COOK_STATUSES, params.get('status')),
      planId: urlNumber(params.get('planId')),
      activity: urlChoice<Activity>(ACTIVITIES, params.get('activity')),
      source: params.get('source') || undefined,
      q: params.get('q')?.trim() || undefined,
      sort,
      dir: sort ? (params.get('dir') === 'desc' ? 'desc' : 'asc') : undefined,
    }
  }, [params])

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
