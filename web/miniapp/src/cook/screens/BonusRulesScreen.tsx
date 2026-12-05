import { useState } from 'react'
import type { BonusRule, BonusRuleInput, BonusType } from '../../api/types.ts'
import { listClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Field, Loading, Screen, Section, Select } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useBonusRules, useOffices, useSave } from '../queries.ts'
import { useApi } from '../routes.ts'

const types: BonusType[] = ['free_delivery', 'gift', 'discount']

/**
 * Bonus qoidalari (SPEC "Bonuslar"): free delivery, a gift or a discount once an office (or every office) reaches a
 * number of orders. Applied once, at the deadline; rules are switched off, not deleted.
 */
export function BonusRulesScreen() {
  const api = useApi()
  const rules = useBonusRules()
  const offices = useOffices()
  const [type, setType] = useState<BonusType>('free_delivery')
  const [officeId, setOfficeId] = useState('')
  const [threshold, setThreshold] = useState('10')
  const [gift, setGift] = useState('')
  const [percent, setPercent] = useState('')

  const officeName = (id: number | null) =>
    id === null ? t('allOffices') : (offices.data?.find((office) => office.id === id)?.name ?? '')

  const add = useSave(
    () =>
      api.post<BonusRule>('/api/cook/bonus-rules', {
        officeId: officeId ? Number(officeId) : null,
        type,
        threshold: toNumber(threshold) ?? 0,
        giftText: type === 'gift' ? gift.trim() : null,
        discountPercent: type === 'discount' ? toNumber(percent) : null,
        active: true,
      } satisfies BonusRuleInput),
    [keys.bonusRules, keys.today],
  )
  const toggle = useSave(
    (rule: BonusRule) => api.put<BonusRule>(`/api/cook/bonus-rules/${rule.id}`, { ...rule, active: !rule.active }),
    [keys.bonusRules, keys.today],
  )

  return (
    <Screen title={t('bonusRulesTitle')}>
      {rules.isPending && <Loading />}
      <ErrorText error={rules.error ?? toggle.error} />
      {rules.data && rules.data.length === 0 && <Empty text={t('empty')} />}
      <ul className={listClass}>
        {rules.data?.map((rule) => (
          <li key={rule.id}>
            <span className={rule.active ? undefined : 'text-tg-hint'}>
              {t('ruleLine', { type: t(`type_${rule.type}`), threshold: String(rule.threshold), office: officeName(rule.officeId) })}
              {rule.giftText && ` · ${rule.giftText}`}
              {rule.discountPercent !== null && ` · ${rule.discountPercent}%`}
            </span>
            <Button variant="link" onClick={() => toggle.mutate(rule)}>
              {rule.active ? t('ruleOff') : t('ruleOn')}
            </Button>
          </li>
        ))}
      </ul>
      <Section title={t('addRule')}>
        <Select
          label={t('bonusType')}
          value={type}
          onChange={(event) => setType(event.target.value as BonusType)}
          options={types.map((value) => ({ value, label: t(`type_${value}`) }))}
        />
        <Select
          label={t('office')}
          value={officeId}
          onChange={(event) => setOfficeId(event.target.value)}
          options={[{ value: '', label: t('allOffices') }, ...(offices.data ?? []).map((office) => ({ value: String(office.id), label: office.name }))]}
        />
        <Field label={t('threshold')} inputMode="numeric" value={threshold} onChange={(event) => setThreshold(event.target.value)} />
        {type === 'gift' && <Field label={t('giftText')} value={gift} onChange={(event) => setGift(event.target.value)} maxLength={100} />}
        {type === 'discount' && <Field label={t('discountPercent')} inputMode="numeric" value={percent} onChange={(event) => setPercent(event.target.value)} />}
        <ErrorText error={add.error} />
        <Button variant="primary" onClick={() => add.mutate(undefined)} busy={add.isPending}>
          {t('addRule')}
        </Button>
      </Section>
    </Screen>
  )
}
