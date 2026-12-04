import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Selector } from '@astryxdesign/core/Selector'
import { TextArea } from '@astryxdesign/core/TextArea'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { usePlans, useUpdateCook } from '../../api/cooks.ts'
import { COOK_STATUSES, MAX_NOTES_LENGTH, type CookDetail, type CookStatus } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel } from '../../i18n/labels.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from './mutationErrors.ts'

const NO_PLAN = 'none'

/** Owner only: status, plan, source and notes, all sent together (PUT replaces them). */
export function CookEditForm({ cook }: { cook: CookDetail }) {
  const plans = usePlans()
  const update = useUpdateCook(cook.id)
  const showToast = useToast()
  const [status, setStatus] = useState<CookStatus>(cook.status)
  const [planId, setPlanId] = useState(cook.planId === null ? NO_PLAN : String(cook.planId))
  const [source, setSource] = useState(cook.source ?? '')
  const [notes, setNotes] = useState(cook.notes ?? '')

  const errors = fieldErrors(update.error)
  const planOptions = [
    { value: NO_PLAN, label: t('cooks.noPlan') },
    // A retired plan is not offered for new choices, but the cook's current one stays selectable.
    ...(plans.data ?? [])
      .filter((plan) => plan.active || plan.id === cook.planId)
      .map((plan) => ({ value: String(plan.id), label: plan.name })),
  ]

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (update.isPending) return
    update.mutate(
      {
        status,
        planId: planId === NO_PLAN ? null : Number(planId),
        source: source.trim() === '' ? null : source.trim(),
        notes: notes.trim() === '' ? null : notes.trim(),
      },
      { onSuccess: () => showToast({ body: t('cook.edit.saved'), uniqueID: 'cook-saved' }) },
    )
  }

  return (
    <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('cook.edit.title')}>
      {update.isError && (
        <Banner
          status="error"
          title={mutationErrorTitle(update.error, t('cook.edit.invalid'), t('cook.edit.failed'))}
        />
      )}
      <Selector
        label={t('cook.edit.status')}
        options={COOK_STATUSES.map((value) => ({ value, label: cookStatusLabel(value) }))}
        value={status}
        onChange={(value) => {
          const next = COOK_STATUSES.find((candidate) => candidate === value)
          if (next) setStatus(next)
        }}
        status={errorStatus(errors.status)}
        isRequired
        width="100%"
      />
      <Selector
        label={t('cook.edit.plan')}
        options={planOptions}
        value={planId}
        onChange={(value) => setPlanId(value ?? NO_PLAN)}
        isLoading={plans.isPending}
        status={errorStatus(errors.planId)}
        width="100%"
      />
      <TextInput
        label={t('cook.edit.source')}
        description={t('cook.edit.sourceHint')}
        value={source}
        onChange={setSource}
        status={errorStatus(errors.source)}
        isOptional
        autoComplete="off"
        width="100%"
      />
      <TextArea
        label={t('cook.edit.notes')}
        description={t('cook.edit.notesHint')}
        value={notes}
        onChange={setNotes}
        maxLength={MAX_NOTES_LENGTH}
        htmlMaxLength={MAX_NOTES_LENGTH}
        rows={5}
        status={errorStatus(errors.notes)}
        isOptional
        width="100%"
      />
      <HStack>
        <Button type="submit" label={t('cook.edit.save')} variant="primary" isLoading={update.isPending} />
      </HStack>
    </VStack>
  )
}
