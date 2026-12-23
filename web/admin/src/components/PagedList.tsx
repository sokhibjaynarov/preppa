import { VStack } from '@astryxdesign/core/Layout'
import { Pagination } from '@astryxdesign/core/Pagination'
import { useEffect, type ReactNode } from 'react'
import { PageLoading } from './PageLoading.tsx'
import { PendingRows } from './PendingRows.tsx'
import { QueryView } from './QueryView.tsx'

/** `PageSize` of the API's lists: orders, audit, bot errors, invoices. */
const PAGE_SIZE = 50

type Props<T> = {
  query: { data: T | undefined; isError: boolean; isPlaceholderData: boolean; refetch: () => unknown }
  page: number
  onPageChange: (page: number, options?: { replace?: boolean }) => void
  /** Shown when the whole list has nothing. */
  empty: ReactNode
  /** The count and the rows; the pager comes under them. */
  children: (data: T) => ReactNode
}

/**
 * One page of a long list. A page without rows is not an empty list: its last row went away (its invoice was just
 * paid), or the link to it is old. It then moves to the last page that has rows.
 */
export function PagedList<T extends { items: readonly unknown[]; total: number }>({
  query,
  page,
  onPageChange,
  empty,
  children,
}: Props<T>) {
  const lastPage = Math.ceil((query.data?.total ?? 0) / PAGE_SIZE)
  const isPastEnd = query.data?.items.length === 0 && lastPage > 0 && page > lastPage

  useEffect(() => {
    if (isPastEnd) onPageChange(lastPage, { replace: true })
  }, [isPastEnd, lastPage, onPageChange])

  const content = (data: T) => {
    if (data.items.length > 0) {
      return (
        <VStack gap={3}>
          {children(data)}
          {data.total > PAGE_SIZE && (
            <Pagination page={page} totalItems={data.total} pageSize={PAGE_SIZE} onChange={(next) => onPageChange(next)} />
          )}
        </VStack>
      )
    }
    if (data.total === 0) return empty
    // Until the last page arrives, the rowless one is all there is to show.
    if (query.isPlaceholderData) return null
    return isPastEnd ? <PageLoading /> : empty
  }

  return (
    <QueryView query={query}>
      {(data) => <PendingRows isPending={query.isPlaceholderData}>{content(data)}</PendingRows>}
    </QueryView>
  )
}
