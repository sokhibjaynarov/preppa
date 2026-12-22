import { notifyManager, useQueryClient } from '@tanstack/react-query'
import type { Query } from '@tanstack/react-query'
import { useCallback, useSyncExternalStore } from 'react'
import { t } from '../i18n/index.ts'
import { useHeadingFallback } from './focus.ts'
import { isGone } from './helpers.ts'

/** On the screen, with data, and its last refresh failed. A 404 is not that: the thing is gone, the screen says so itself. */
function isStale(query: Query): boolean {
  return query.state.data !== undefined && query.state.status === 'error' && !isGone(query.state.error)
}

function Bar({ retrying, onRetry }: { retrying: boolean; onRetry: () => void }) {
  const bar = useHeadingFallback<HTMLDivElement>()
  return (
    <div ref={bar} className="pointer-events-auto flex max-w-full items-center gap-1 rounded-control bg-tg-text pr-2 pl-4 text-sm text-tg-bg shadow-lg">
      <span className="min-w-0 break-words">{t('notUpdated')}</span>
      {/* `aria-disabled`, not `disabled`, which would drop the focus. `!`: over the page-wide ring, whose color is for the page's own background. */}
      <button
        type="button"
        className="min-h-11 shrink-0 px-2 font-semibold underline underline-offset-2 focus-visible:-outline-offset-2! focus-visible:outline-current! aria-disabled:opacity-70"
        aria-disabled={retrying || undefined}
        onClick={() => {
          if (!retrying) onRetry()
        }}
      >
        {t('retryLoad')}
      </button>
    </div>
  )
}

/**
 * One per app: when a background refresh fails, the screens keep what they have and this small bar says so, with a retry.
 * It watches every query on the screen, so a screen shows an error of its own only while it has no data at all. Fixed at
 * the bottom: seen wherever the screen was scrolled to, and it moves nothing under a finger.
 */
export function StaleNote({ overTabBar = false }: { overTabBar?: boolean }) {
  const client = useQueryClient()
  const cache = client.getQueryCache()
  const subscribe = useCallback((changed: () => void) => cache.subscribe(notifyManager.batchCalls(changed)), [cache])
  const state = useSyncExternalStore(subscribe, () => {
    const stale = cache.findAll({ type: 'active', predicate: isStale })
    if (stale.length === 0) return 'fresh'
    return stale.some((query) => query.state.fetchStatus === 'fetching') ? 'retrying' : 'stale'
  })

  return (
    // The live region is always in the page, so a screen reader announces the text when it appears.
    <div
      aria-live="polite"
      className={`pointer-events-none fixed inset-x-0 z-30 flex justify-center px-4 ${overTabBar ? 'bottom-[calc(72px+env(safe-area-inset-bottom))]' : 'bottom-[calc(12px+env(safe-area-inset-bottom))]'}`}
    >
      {state !== 'fresh' && <Bar retrying={state === 'retrying'} onRetry={() => void client.refetchQueries({ type: 'active', predicate: isStale })} />}
    </div>
  )
}
