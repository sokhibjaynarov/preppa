import { Banner } from '@astryxdesign/core/Banner'
import { VStack } from '@astryxdesign/core/Layout'
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList'
import type { OutboxState } from '../../api/types.ts'
import { useNow } from '../../components/useNow.ts'
import { formatDateTime, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

/** A message normally leaves within seconds; one that waits longer than this points to a bot or to Telegram. */
const STUCK_MINUTES = 15

/** "Xabarlar navbati": the bots' unsent messages. */
export function OutboxPanel({ outbox }: { outbox: OutboxState }) {
  const now = useNow()
  const minutes =
    outbox.oldestPendingAt === null ? 0 : Math.floor((now - new Date(outbox.oldestPendingAt).getTime()) / 60_000)
  return (
    <VStack gap={3}>
      {minutes >= STUCK_MINUTES && (
        <Banner status="warning" title={t('monitoring.outbox.stuck', { minutes: formatNumber(minutes) })} />
      )}
      <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
        <MetadataListItem label={t('monitoring.outbox.pending')}>{formatNumber(outbox.pending)}</MetadataListItem>
        <MetadataListItem label={t('monitoring.outbox.oldest')}>{formatDateTime(outbox.oldestPendingAt)}</MetadataListItem>
        <MetadataListItem label={t('monitoring.outbox.failed')}>{formatNumber(outbox.failedLastDay)}</MetadataListItem>
      </MetadataList>
    </VStack>
  )
}
