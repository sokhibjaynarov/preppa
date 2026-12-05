import { Badge } from '@astryxdesign/core/Badge'
import { Button } from '@astryxdesign/core/Button'
import { EmptyState } from '@astryxdesign/core/EmptyState'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Table, pixel, proportional, type TableColumn } from '@astryxdesign/core/Table'
import { Text } from '@astryxdesign/core/Text'
import { useMemo, useState } from 'react'
import { usePlans } from '../../api/cooks.ts'
import type { Plan } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { formatMoney, formatNumber } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { PlanDialog } from './PlanDialog.tsx'

type Row = Plan & Record<string, unknown>

/** The plans: the owner sets the prices here (none are in the code, decision 1). */
export function PlansTab() {
  const plans = usePlans()
  const [editing, setEditing] = useState<Plan | null | undefined>(undefined)
  const rows = useMemo<Row[]>(() => (plans.data ?? []).map((plan) => ({ ...plan })), [plans.data])

  const columns = useMemo<TableColumn<Row>[]>(
    () => [
      { key: 'name', header: t('plans.col.name'), width: proportional(2, { minWidth: 140 }), renderCell: (plan) => plan.name },
      {
        key: 'monthlyPrice',
        header: t('plans.col.monthly'),
        width: pixel(160),
        align: 'end',
        renderCell: (plan) => <Text hasTabularNumbers>{formatMoney(plan.monthlyPrice)}</Text>,
      },
      {
        key: 'perOrderPrice',
        header: t('plans.col.perOrder'),
        width: pixel(150),
        align: 'end',
        renderCell: (plan) => <Text hasTabularNumbers>{formatMoney(plan.perOrderPrice)}</Text>,
      },
      {
        key: 'trialDays',
        header: t('plans.col.trialDays'),
        width: pixel(130),
        align: 'end',
        renderCell: (plan) => <Text hasTabularNumbers>{formatNumber(plan.trialDays)}</Text>,
      },
      {
        key: 'cooks',
        header: t('plans.col.cooks'),
        width: pixel(110),
        align: 'end',
        renderCell: (plan) => <Text hasTabularNumbers>{formatNumber(plan.cooks)}</Text>,
      },
      {
        key: 'active',
        header: t('plans.col.active'),
        width: pixel(120),
        renderCell: (plan) => (
          <Badge variant={plan.active ? 'success' : 'neutral'} label={t(plan.active ? 'plans.active' : 'plans.inactive')} />
        ),
      },
      {
        key: 'edit',
        header: '',
        width: pixel(140),
        renderCell: (plan) => (
          <Button
            label={t('plans.edit')}
            tooltip={t('plans.editPlan', { name: plan.name })}
            size="sm"
            variant="secondary"
            onClick={() => setEditing(plan)}
          />
        ),
      },
    ],
    [],
  )

  return (
    <VStack gap={4}>
      <HStack>
        <Button label={t('plans.new')} variant="primary" onClick={() => setEditing(null)} />
      </HStack>
      {plans.isPending ? (
        <PageLoading />
      ) : plans.isError ? (
        <QueryError onRetry={() => void plans.refetch()} />
      ) : rows.length === 0 ? (
        <EmptyState title={t('plans.empty')} description={t('plans.emptyDescription')} />
      ) : (
        <Table<Row> data={rows} columns={columns} idKey="id" hasHover density="balanced" aria-label={t('plans.table')} />
      )}
      {editing !== undefined && <PlanDialog key={editing?.id ?? 'new'} plan={editing} onClose={() => setEditing(undefined)} />}
    </VStack>
  )
}
