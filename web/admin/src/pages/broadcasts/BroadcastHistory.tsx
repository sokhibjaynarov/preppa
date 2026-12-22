import { Badge } from '@astryxdesign/core/Badge'
import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo } from 'react'
import { useBroadcasts } from '../../api/broadcasts.ts'
import type { Broadcast } from '../../api/types.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { broadcastAudienceLabel, broadcastStatusLabel, broadcastStatusVariant } from '../../i18n/labels.ts'

type Row = Broadcast & Record<string, unknown>

function columns(onResume: (draft: Broadcast) => void): TableColumn<Row>[] {
  return [
    { key: 'createdAt', header: t('broadcasts.col.date'), width: pixel(150), renderCell: (item) => formatDateTime(item.createdAt) },
    { key: 'text', header: t('broadcasts.col.text'), width: proportional(3, { minWidth: 200 }) },
    {
      key: 'audience',
      header: t('broadcasts.col.audience'),
      width: proportional(2, { minWidth: 140 }),
      renderCell: (item) => broadcastAudienceLabel(item.audience),
    },
    {
      key: 'status',
      header: t('broadcasts.col.status'),
      width: pixel(150),
      renderCell: (item) => <Badge variant={broadcastStatusVariant(item.status)} label={broadcastStatusLabel(item.status)} />,
    },
    { key: 'recipientCount', header: t('broadcasts.col.recipients'), width: pixel(100), align: 'end', renderCell: (item) => <Text hasTabularNumbers>{item.recipientCount}</Text> },
    { key: 'sent', header: t('broadcasts.col.sent'), width: pixel(90), align: 'end', renderCell: (item) => <Text hasTabularNumbers>{item.sent}</Text> },
    { key: 'failed', header: t('broadcasts.col.failed'), width: pixel(90), align: 'end', renderCell: (item) => <Text hasTabularNumbers>{item.failed}</Text> },
    { key: 'pending', header: t('broadcasts.col.pending'), width: pixel(100), align: 'end', renderCell: (item) => <Text hasTabularNumbers>{item.pending}</Text> },
    {
      key: 'resume',
      header: '',
      width: pixel(180),
      renderCell: (item) =>
        item.status === 'draft' ? (
          <Button label={t('broadcasts.resume')} size="sm" variant="secondary" onClick={() => onResume(item)} />
        ) : null,
    },
  ]
}

/** The last 50 broadcasts with what Telegram took (sent), refused for good (failed) and still holds (pending). */
export function BroadcastHistory({ onResume }: { onResume: (draft: Broadcast) => void }) {
  const query = useBroadcasts()
  const rows = useMemo<Row[]>(() => (query.data ?? []).map((item) => ({ ...item })), [query.data])

  return (
    <VStack gap={4}>
      <Heading level={2}>{t('broadcasts.history')}</Heading>
      <QueryView query={query}>
        {() =>
          rows.length === 0 ? (
            <EmptyState title={t('broadcasts.empty')} description={t('broadcasts.emptyDescription')} />
          ) : (
            <Table<Row> data={rows} columns={columns(onResume)} idKey="id" hasHover aria-label={t('broadcasts.table')} />
          )
        }
      </QueryView>
    </VStack>
  )
}
