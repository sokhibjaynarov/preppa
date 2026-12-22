import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { TextArea } from '@astryxdesign/core/TextArea'
import { useState, type FormEvent } from 'react'
import { ApiError } from '../../api/client.ts'
import { useBlockCook, useReleaseOwner, useUnblockCook } from '../../api/cooks.ts'
import { MAX_REASON_LENGTH, MIN_REASON_LENGTH } from '../../api/impersonation.ts'
import type { CookDetail } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from './mutationErrors.ts'

type Props = {
  cook: CookDetail
  mode: 'block' | 'unblock' | 'release'
  onClose: () => void
}

/** Releasing waits until the cook's unpaid invoices are closed (409 `open_invoices`): the owner is told where. */
function errorTitle(error: unknown): string {
  if (error instanceof ApiError && error.title === 'open_invoices') {
    return t('cook.release.openInvoices', { count: error.count ?? 1 })
  }
  return mutationErrorTitle(error, t('cook.reason.invalid'), t('cook.action.failed'))
}

/**
 * Owner only: blocking, unblocking and "Egasini bo'shatish" all need a reason (3–500 characters), which goes to the
 * audit log.
 */
export function BlockDialog({ cook, mode, onClose }: Props) {
  const block = useBlockCook(cook.id)
  const unblock = useUnblockCook(cook.id)
  const release = useReleaseOwner(cook.id)
  const mutation = mode === 'block' ? block : mode === 'unblock' ? unblock : release
  const [reason, setReason] = useState('')
  const trimmed = reason.trim()
  const isValid = trimmed.length >= MIN_REASON_LENGTH && trimmed.length <= MAX_REASON_LENGTH
  const errors = fieldErrors(mutation.error)
  const title = t(`cook.${mode}.title`)

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (mutation.isPending || !isValid) return
    mutation.mutate(trimmed, { onSuccess: onClose })
  }

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={520}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={title}>
        <DialogHeader title={title} onOpenChange={(open) => !open && onClose()} />
        <Text textWrap="pretty">{t(`cook.${mode}.description`, { cook: cook.name })}</Text>
        {mode === 'release' && <Banner status="info" title={t('cook.release.next')} />}
        {mutation.isError && <Banner status="error" title={errorTitle(mutation.error)} />}
        <TextArea
          label={t('cook.reason')}
          value={reason}
          onChange={setReason}
          maxLength={MAX_REASON_LENGTH}
          htmlMaxLength={MAX_REASON_LENGTH}
          rows={3}
          status={errorStatus(errors.reason)}
          isRequired
          width="100%"
        />
        <HStack gap={2} hAlign="end">
          <Button label={t('common.close')} variant="ghost" onClick={onClose} />
          <Button
            type="submit"
            label={t(`cook.${mode}.submit`)}
            variant={mode === 'unblock' ? 'primary' : 'destructive'}
            isLoading={mutation.isPending}
            isDisabled={!isValid}
          />
        </HStack>
      </VStack>
    </Dialog>
  )
}
