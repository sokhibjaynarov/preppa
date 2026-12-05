import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { useBillingSettings, useSaveBillingSettings } from '../../api/billing.ts'
import type { BillingSettings } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from '../cook/mutationErrors.ts'

/** The platform card (owner; the payment term is on the Settings page). The card lives only in `settings`, never in the code. */
export function PaymentDetailsForm() {
  const settings = useBillingSettings()
  if (settings.isPending) return <PageLoading />
  if (settings.isError) return <QueryError onRetry={() => void settings.refetch()} />
  return <PaymentDetailsFields initial={settings.data} />
}

function PaymentDetailsFields({ initial }: { initial: BillingSettings }) {
  const save = useSaveBillingSettings()
  const showToast = useToast()
  const [cardNumber, setCardNumber] = useState(initial.cardNumber ?? '')
  const [cardHolder, setCardHolder] = useState(initial.cardHolder ?? '')
  const errors = fieldErrors(save.error)

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (save.isPending) return
    save.mutate(
      {
        cardNumber: cardNumber.trim() === '' ? null : cardNumber.trim(),
        cardHolder: cardHolder.trim() === '' ? null : cardHolder.trim(),
      },
      { onSuccess: () => showToast({ body: t('settings.saved'), uniqueID: 'billing-settings-saved' }) },
    )
  }

  return (
    <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('settings.title')} maxWidth={560}>
      <Text color="secondary" textWrap="pretty">
        {t('settings.description')}
      </Text>
      {save.isError && <Banner status="error" title={mutationErrorTitle(save.error, t('settings.invalid'), t('settings.failed'))} />}
      <TextInput
        label={t('settings.cardNumber')}
        value={cardNumber}
        onChange={setCardNumber}
        inputMode="numeric"
        autoComplete="off"
        status={errorStatus(errors.cardNumber)}
        isOptional
        width="100%"
      />
      <TextInput
        label={t('settings.cardHolder')}
        value={cardHolder}
        onChange={setCardHolder}
        autoComplete="off"
        status={errorStatus(errors.cardHolder)}
        isOptional
        width="100%"
      />
      <HStack>
        <Button type="submit" label={t('settings.save')} variant="primary" isLoading={save.isPending} />
      </HStack>
    </VStack>
  )
}
