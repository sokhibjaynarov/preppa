import { Grid } from '@astryxdesign/core/Grid'
import { Selector } from '@astryxdesign/core/Selector'
import { useCallback } from 'react'
import { ACTIVITIES, COOK_STATUSES, type CookListQuery, type Plan } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { activityLabel, cookStatusLabel } from '../../i18n/labels.ts'
import { CookSearchInput } from './CookSearchInput.tsx'
import type { CookListParam } from './useCookListParams.ts'

type Props = {
  query: CookListQuery
  plans: Plan[]
  sources: string[]
  onChange: (changes: Partial<Record<CookListParam, string | null>>, options?: { replace?: boolean }) => void
}

export function CookFilters({ query, plans, sources, onChange }: Props) {
  const commitSearch = useCallback((q: string) => onChange({ q }, { replace: true }), [onChange])

  return (
    <Grid columns={{ minWidth: 200, repeat: 'fit' }} gap={3} role="search" aria-label={t('cooks.filters')}>
      <CookSearchInput value={query.q ?? ''} onCommit={commitSearch} />
      <Selector
        label={t('cooks.filter.status')}
        placeholder={t('cooks.filter.any')}
        options={COOK_STATUSES.map((status) => ({ value: status, label: cookStatusLabel(status) }))}
        value={query.status ?? null}
        onChange={(status) => onChange({ status })}
        hasClear
        width="100%"
      />
      <Selector
        label={t('cooks.filter.plan')}
        placeholder={t('cooks.filter.any')}
        options={plans.map((plan) => ({ value: String(plan.id), label: plan.name }))}
        value={query.planId === undefined ? null : String(query.planId)}
        onChange={(planId) => onChange({ planId })}
        hasClear
        width="100%"
      />
      <Selector
        label={t('cooks.filter.activity')}
        placeholder={t('cooks.filter.any')}
        options={ACTIVITIES.map((activity) => ({ value: activity, label: activityLabel(activity) }))}
        value={query.activity ?? null}
        onChange={(activity) => onChange({ activity })}
        hasClear
        width="100%"
      />
      <Selector
        label={t('cooks.filter.source')}
        placeholder={t('cooks.filter.any')}
        options={sources.map((source) => ({ value: source, label: source }))}
        value={query.source ?? null}
        onChange={(source) => onChange({ source })}
        hasClear
        width="100%"
      />
    </Grid>
  )
}
