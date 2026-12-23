import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import type { ReactNode } from 'react'
import { t } from '../i18n/index.ts'
import { PageLoading } from './PageLoading.tsx'
import { QueryError } from './QueryError.tsx'

type Query<T> = {
  data: T | undefined
  isError: boolean
  refetch: () => unknown
}

type Props<T> = {
  query: Query<T>
  children: (data: T) => ReactNode
}

/**
 * Loading, then the data. The error screen replaces the page only when there is nothing to show: a failed
 * background refetch keeps the content (and whatever is typed in it) under a small note with a retry.
 */
export function QueryView<T>({ query, children }: Props<T>) {
  const retry = () => void query.refetch()
  if (query.data === undefined) return query.isError ? <QueryError onRetry={retry} /> : <PageLoading />
  return (
    <>
      {query.isError && (
        <Banner
          status="warning"
          title={t('common.stale')}
          endContent={<Button label={t('common.retry')} variant="secondary" size="sm" onClick={retry} />}
        />
      )}
      {children(query.data)}
    </>
  )
}
