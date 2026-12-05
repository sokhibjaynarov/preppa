import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { CheckboxInput } from '@astryxdesign/core/CheckboxInput'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { RadioList, RadioListItem } from '@astryxdesign/core/RadioList'
import { Text } from '@astryxdesign/core/Text'
import { TextArea } from '@astryxdesign/core/TextArea'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client.ts'
import { MAX_REASON_LENGTH, MIN_REASON_LENGTH, useStartImpersonation } from '../../api/impersonation.ts'
import type { CookDetail } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { t } from '../../i18n/index.ts'
import { mutationErrorTitle } from './mutationErrors.ts'

type Props = {
  cook: CookDetail
  onClose: () => void
}

type Mode = 'view' | 'write'

/**
 * "Oshpaz nomidan kirish": a reason is required. Support can only view; the owner may pick "O'zgartirish bilan",
 * which needs a ticked confirmation. The Mini App opens in a new tab (opened inside the submit click).
 */
export function ImpersonateDialog({ cook, onClose }: Props) {
  const isOwner = useIsOwner()
  const start = useStartImpersonation(cook.id)
  const [reason, setReason] = useState('')
  const [mode, setMode] = useState<Mode>('view')
  const [confirmed, setConfirmed] = useState(false)
  const [isPending, setIsPending] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const trimmed = reason.trim()
  const isWrite = isOwner && mode === 'write'
  const canSubmit =
    trimmed.length >= MIN_REASON_LENGTH && trimmed.length <= MAX_REASON_LENGTH && (!isWrite || confirmed)

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (isPending || !canSubmit) return
    setIsPending(true)
    setError(null)
    start({ reason: trimmed, write: isWrite }).then(
      () => onClose(),
      (failure: unknown) => {
        setError(failure)
        setIsPending(false)
      },
    )
  }

  function changeMode(value: string) {
    setMode(value === 'write' ? 'write' : 'view')
    setConfirmed(false)
  }

  const errorTitle =
    error instanceof ApiError && error.status === 503
      ? t('cook.impersonate.unavailable')
      : mutationErrorTitle(error, t('cook.reason.invalid'), t('cook.action.failed'))

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={520}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('cook.impersonate')}>
        <DialogHeader title={t('cook.impersonate')} onOpenChange={(open) => !open && onClose()} />
        <Text textWrap="pretty">{t('cook.impersonate.description')}</Text>
        {error !== null && <Banner status="error" title={errorTitle} />}
        <TextArea
          label={t('cook.reason')}
          value={reason}
          onChange={setReason}
          maxLength={MAX_REASON_LENGTH}
          htmlMaxLength={MAX_REASON_LENGTH}
          rows={3}
          isRequired
          width="100%"
        />
        {isOwner && (
          <RadioList label={t('cook.impersonate.mode')} value={mode} onChange={changeMode}>
            <RadioListItem value="view" label={t('cook.impersonate.view')} />
            <RadioListItem value="write" label={t('cook.impersonate.write')} />
          </RadioList>
        )}
        {isWrite && (
          <VStack gap={3}>
            <Banner status="warning" title={t('cook.impersonate.warning')} />
            <CheckboxInput label={t('cook.impersonate.confirm')} value={confirmed} onChange={setConfirmed} />
          </VStack>
        )}
        <HStack gap={2} hAlign="end">
          <Button label={t('common.close')} variant="ghost" onClick={onClose} />
          <Button
            type="submit"
            label={t('cook.impersonate.submit')}
            variant={isWrite ? 'destructive' : 'primary'}
            isLoading={isPending}
            isDisabled={!canSubmit}
          />
        </HStack>
      </VStack>
    </Dialog>
  )
}
