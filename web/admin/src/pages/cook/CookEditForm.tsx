import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Selector } from '@astryxdesign/core/Selector'
import { TextArea } from '@astryxdesign/core/TextArea'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useIsFetching } from '@tanstack/react-query'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client.ts'
import { usePlans, useUpdateCook } from '../../api/cooks.ts'
import { queryKeys } from '../../api/queryKeys.ts'
import { COOK_STATUSES, MAX_NOTES_LENGTH, type CookDetail, type CookStatus, type UpdateCookRequest } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel } from '../../i18n/labels.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from './mutationErrors.ts'

const NO_PLAN = 'none'

/** What the admin changed, each with the value it replaced; an untouched field follows the cook. */
type Draft = {
  status?: { value: CookStatus; base: CookStatus }
  planId?: { value: string; base: string }
  source?: { value: string; base: string }
  notes?: { value: string; base: string }
}

function planValue(planId: number | null): string {
  return planId === null ? NO_PLAN : String(planId)
}

/** Owner only: status, plan, source and notes. A save sends only what changed, so it never undoes a block or a payment. */
export function CookEditForm({ cook }: { cook: CookDetail }) {
  const plans = usePlans()
  const update = useUpdateCook(cook.id)
  const showToast = useToast()
  const [draft, setDraft] = useState<Draft>({})
  const [moved, setMoved] = useState<{ status?: boolean; plan?: boolean }>({})
  const current = {
    status: cook.status,
    planId: planValue(cook.planId),
    source: cook.source ?? '',
    notes: cook.notes ?? '',
  }

  const isConflict = update.error instanceof ApiError && update.error.status === 409

  // A block, a payment or a job changed a field the admin had picked a value for: show the new one. A choice made
  // for the old value is dropped even when the cook became just that: sent again, it would be refused every time.
  const statusMoved = draft.status !== undefined && draft.status.base !== current.status
  const planMoved = draft.planId !== undefined && draft.planId.base !== current.planId
  if (statusMoved || planMoved) {
    setDraft((previous) => ({
      ...previous,
      status: statusMoved ? undefined : previous.status,
      planId: planMoved ? undefined : previous.planId,
    }))
    // The picked value itself is worth a word only when a save was refused because of it.
    setMoved((previous) => ({
      status: previous.status || (statusMoved && (isConflict || draft.status?.value !== current.status)),
      plan: previous.plan || (planMoved && (isConflict || draft.planId?.value !== current.planId)),
    }))
  }

  // A refusal (409) reads the card again, and the field that moved then says why nothing was saved.
  const isRereading = useIsFetching({ queryKey: queryKeys.cook(cook.id) }) > 0
  const isExplained = isConflict && (isRereading || moved.status || moved.plan)

  const status = draft.status?.value ?? current.status
  const planId = draft.planId?.value ?? current.planId
  const source = draft.source?.value ?? current.source
  const notes = draft.notes?.value ?? current.notes

  function edit<K extends keyof Draft>(field: K, value: NonNullable<Draft[K]>['value']) {
    setDraft((previous) => ({ ...previous, [field]: { value, base: previous[field]?.base ?? current[field] } }))
  }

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
    setMoved({})
    const body: UpdateCookRequest = {}
    if (draft.status && draft.status.value !== draft.status.base) {
      body.status = draft.status.value
      body.expectedStatus = draft.status.base
    }
    if (draft.planId && draft.planId.value !== draft.planId.base) {
      const toId = (value: string) => (value === NO_PLAN ? null : Number(value))
      body.planId = toId(draft.planId.value)
      body.expectedPlanId = toId(draft.planId.base)
    }
    if (draft.source && draft.source.value.trim() !== draft.source.base.trim()) body.source = draft.source.value.trim() || null
    if (draft.notes && draft.notes.value.trim() !== draft.notes.base.trim()) body.notes = draft.notes.value.trim() || null
    const submitted = draft
    update.mutate(body, {
      onSuccess: () => {
        // What was typed while the save was on its way stays.
        setDraft((previous) => ({
          status: previous.status === submitted.status ? undefined : previous.status,
          planId: previous.planId === submitted.planId ? undefined : previous.planId,
          source: previous.source === submitted.source ? undefined : previous.source,
          notes: previous.notes === submitted.notes ? undefined : previous.notes,
        }))
        showToast({ body: t('cook.edit.saved'), uniqueID: 'cook-saved' })
      },
    })
  }

  return (
    <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('cook.edit.title')}>
      {moved.status && <Banner status="warning" title={t('cook.edit.statusMoved', { status: cookStatusLabel(cook.status) })} />}
      {moved.plan && <Banner status="warning" title={t('cook.edit.planMoved', { plan: cook.planName ?? t('cooks.noPlan') })} />}
      {update.isError && !isExplained && (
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
          if (next) edit('status', next)
        }}
        status={errorStatus(errors.status)}
        isRequired
        width="100%"
      />
      <Selector
        label={t('cook.edit.plan')}
        options={planOptions}
        value={planId}
        onChange={(value) => edit('planId', value ?? NO_PLAN)}
        isLoading={plans.isPending}
        status={errorStatus(errors.planId)}
        width="100%"
      />
      <TextInput
        label={t('cook.edit.source')}
        description={t('cook.edit.sourceHint')}
        value={source}
        onChange={(value) => edit('source', value)}
        status={errorStatus(errors.source)}
        isOptional
        autoComplete="off"
        width="100%"
      />
      <TextArea
        label={t('cook.edit.notes')}
        description={t('cook.edit.notesHint')}
        value={notes}
        onChange={(value) => edit('notes', value)}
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
