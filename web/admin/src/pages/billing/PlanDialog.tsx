import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { NumberInput } from '@astryxdesign/core/NumberInput'
import { Switch } from '@astryxdesign/core/Switch'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { useSavePlan } from '../../api/billing.ts'
import {
  MAX_MONTHLY_PRICE,
  MAX_PER_ORDER_PRICE,
  MAX_PLAN_TRIAL_DAYS,
  type Plan,
} from '../../api/types.ts'
import { MoneyInput } from '../../components/MoneyInput.tsx'
import { formatMoney } from '../../format/format.ts'
import { parseMoney } from '../../format/money.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from '../cook/mutationErrors.ts'

type Props = {
  /** null: a new plan. */
  plan: Plan | null
  onClose: () => void
}

/** Create or edit a plan (owner). A plan is never deleted: it is deactivated. */
export function PlanDialog({ plan, onClose }: Props) {
  const save = useSavePlan()
  const showToast = useToast()
  const [name, setName] = useState(plan?.name ?? '')
  const [monthly, setMonthly] = useState(plan === null ? '' : String(plan.monthlyPrice))
  const [perOrder, setPerOrder] = useState(plan === null ? '0' : String(plan.perOrderPrice))
  const [local, setLocal] = useState<Record<string, string>>({})
  const [trialDays, setTrialDays] = useState<number>(plan?.trialDays ?? 14)
  const [active, setActive] = useState(plan?.active ?? true)
  const errors = { ...fieldErrors(save.error), ...local }
  const title = t(plan === null ? 'plan.dialog.create' : 'plan.dialog.edit')

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (save.isPending) return
    const monthlyPrice = parseMoney(monthly)
    const perOrderPrice = parseMoney(perOrder)
    const problems: Record<string, string> = {}
    const check = (field: string, value: number | undefined, max: number) => {
      if (value === undefined || value > max) problems[field] = t('plan.priceRange', { max: formatMoney(max) })
    }
    check('monthlyPrice', monthlyPrice, MAX_MONTHLY_PRICE)
    check('perOrderPrice', perOrderPrice, MAX_PER_ORDER_PRICE)
    setLocal(problems)
    if (monthlyPrice === undefined || perOrderPrice === undefined || Object.keys(problems).length > 0) return
    save.mutate(
      {
        id: plan?.id ?? null,
        body: {
          name: name.trim(),
          monthlyPrice,
          perOrderPrice,
          trialDays,
          ...(plan === null ? {} : { active }),
        },
      },
      {
        onSuccess: () => {
          showToast({ body: t('plan.saved'), uniqueID: 'plan-saved' })
          onClose()
        },
      },
    )
  }

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={520}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={title}>
        <DialogHeader title={title} onOpenChange={(open) => !open && onClose()} />
        {save.isError && <Banner status="error" title={mutationErrorTitle(save.error, t('plan.invalid'), t('plan.failed'))} />}
        <TextInput
          label={t('plan.field.name')}
          value={name}
          onChange={setName}
          status={errorStatus(errors.name)}
          isRequired
          autoComplete="off"
          width="100%"
        />
        <MoneyInput label={t('plan.field.monthly')} value={monthly} onChange={setMonthly} errorMessage={errors.monthlyPrice} />
        <MoneyInput label={t('plan.field.perOrder')} value={perOrder} onChange={setPerOrder} errorMessage={errors.perOrderPrice} />
        <NumberInput
          label={t('plan.field.trialDays')}
          value={trialDays}
          onChange={setTrialDays}
          min={0}
          max={MAX_PLAN_TRIAL_DAYS}
          isIntegerOnly
          status={errorStatus(errors.trialDays)}
          width="100%"
        />
        {plan !== null && <Switch label={t('plan.field.active')} value={active} onChange={setActive} />}
        <Text type="supporting" color="secondary">
          {t('plan.priceHint')}
        </Text>
        <HStack gap={2} hAlign="end">
          <Button label={t('common.cancel')} variant="ghost" onClick={onClose} />
          <Button type="submit" label={t('plan.save')} variant="primary" isLoading={save.isPending} />
        </HStack>
      </VStack>
    </Dialog>
  )
}
