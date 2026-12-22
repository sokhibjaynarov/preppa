import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { NumberInput } from '@astryxdesign/core/NumberInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client.ts'
import { useExtendTrial } from '../../api/cooks.ts'
import { MAX_TRIAL_EXTENSION_DAYS } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from './mutationErrors.ts'

const DEFAULT_DAYS = 7

/** Owner only, cook on trial: adds 1–90 days (an expired trial restarts from now). */
export function ExtendTrialForm({ cookId, trialEndsAt }: { cookId: number; trialEndsAt: string | null }) {
  const extend = useExtendTrial(cookId)
  const showToast = useToast()
  const [days, setDays] = useState<number>(DEFAULT_DAYS)
  const errors = fieldErrors(extend.error)

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (extend.isPending) return
    extend.mutate({ days, expectedTrialEndsAt: trialEndsAt ?? undefined }, {
      onSuccess: () => showToast({ body: t('cook.trial.done'), uniqueID: 'trial-extended' }),
    })
  }

  return (
    <VStack as="form" gap={3} onSubmit={handleSubmit} aria-labelledby="extend-trial-heading">
      <Heading level={4} accessibilityLevel={3} id="extend-trial-heading">
        {t('cook.trial.title')}
      </Heading>
      {extend.isError && (
        <Banner
          status="error"
          title={
            extend.error instanceof ApiError && extend.error.title === 'trial_changed'
              ? t('cook.trial.moved')
              : mutationErrorTitle(extend.error, errors.status ?? t('cook.trial.failed'), t('cook.trial.failed'))
          }
        />
      )}
      <HStack gap={3} vAlign="end" wrap="wrap">
        <NumberInput
          label={t('cook.trial.days')}
          value={days}
          onChange={setDays}
          min={1}
          max={MAX_TRIAL_EXTENSION_DAYS}
          isIntegerOnly
          status={errorStatus(errors.days)}
          width={200}
        />
        <Button type="submit" label={t('cook.trial.submit')} variant="secondary" isLoading={extend.isPending} />
      </HStack>
    </VStack>
  )
}
