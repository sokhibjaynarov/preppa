import { EmptyState } from '@astryxdesign/core/EmptyState'
import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { Table, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo } from 'react'
import type { AttentionItem } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { attentionText } from './attentionText.ts'

type Row = {
  key: string
  cookId: number | null
  cookName: string | null
  reason: string
}

function columns(): TableColumn<Row>[] {
  return [
    {
      key: 'cook',
      header: t('attention.cook'),
      width: proportional(1),
      renderCell: (row) =>
        row.cookId === null ? (
          <Text>{t('attention.platformBot')}</Text>
        ) : (
          <Link href={`/cooks/${row.cookId}`}>{row.cookName ?? `#${row.cookId}`}</Link>
        ),
    },
    { key: 'reason', header: t('attention.reason'), width: proportional(2) },
  ]
}

export function AttentionList({ items }: { items: AttentionItem[] }) {
  const rows = useMemo<Row[]>(
    () =>
      items.map((item, index) => ({
        key: `${item.kind}-${item.cookId ?? 'platform'}-${index}`,
        cookId: item.cookId,
        cookName: item.cookName,
        reason: attentionText(item),
      })),
    [items],
  )

  return (
    <VStack gap={3} as="section" aria-labelledby="attention-heading">
      <Heading level={3} accessibilityLevel={2} id="attention-heading">
        {t('attention.title')}
      </Heading>
      {rows.length === 0 ? (
        <EmptyState
          title={t('attention.empty')}
          description={t('attention.emptyDescription')}
          headingLevel={3}
          isCompact
        />
      ) : (
        <Table<Row> data={rows} columns={columns()} idKey="key" hasHover aria-label={t('attention.title')} />
      )}
    </VStack>
  )
}
