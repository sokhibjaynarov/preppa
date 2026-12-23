import { Center } from '@astryxdesign/core/Center'
import { VStack } from '@astryxdesign/core/Layout'
import { Spinner } from '@astryxdesign/core/Spinner'
import type { ReactNode } from 'react'
import { t } from '../i18n/index.ts'

type Props = {
  /** The rows are of the previous filter or page (`isPlaceholderData`). */
  isPending: boolean
  children: ReactNode
}

/**
 * A list whose filter or page was just changed: until the answer comes the old rows stay, dimmed under a spinner
 * (`index.css`: only when it takes a moment), so nobody reads them as the new choice's. The frame around the rows is
 * always there: a pager that was pressed keeps the focus.
 */
export function PendingRows({ isPending, children }: Props) {
  return (
    <VStack className={isPending ? 'pending-rows' : undefined} aria-busy={isPending}>
      <VStack>{children}</VStack>
      {isPending && (
        <Center axis="horizontal" padding={4}>
          <Spinner size="lg" aria-label={t('common.loading')} />
        </Center>
      )}
    </VStack>
  )
}
