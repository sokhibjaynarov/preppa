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
  const [monthlyPrice, setMonthlyPrice] = useState<number>(plan?.monthlyPrice ?? 0)
  const [perOrderPrice, setPerOrderPrice] = useState<number>(plan?.perOrderPrice ?? 0)
  const [trialDays, setTrialDays] = useState<number>(plan?.trialDays ?? 14)
  const [active, setActive] = useState(plan?.active ?? true)
  const errors = fieldErrors(save.error)
  const title = t(plan === null ? 'plan.dialog.create' : 'plan.dialog.edit')

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (save.isPending) return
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
        <NumberInput
          label={t('plan.field.monthly')}
          value={monthlyPrice}
          onChange={setMonthlyPrice}
          min={0}
          max={MAX_MONTHLY_PRICE}
          isIntegerOnly
          status={errorStatus(errors.monthlyPrice)}
          width="100%"
        />
        <NumberInput
          label={t('plan.field.perOrder')}
          value={perOrderPrice}
          onChange={setPerOrderPrice}
          min={0}
          max={MAX_PER_ORDER_PRICE}
          isIntegerOnly
          status={errorStatus(errors.perOrderPrice)}
          width="100%"
        />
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
