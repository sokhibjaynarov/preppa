import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { TextArea } from '@astryxdesign/core/TextArea'
import { useState, type FormEvent, type ReactNode } from 'react'
import { MAX_REASON_LENGTH, MIN_REASON_LENGTH } from '../../api/impersonation.ts'
import { t } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from './mutationErrors.ts'

/** The part of a TanStack mutation the dialog needs; its variable is the trimmed reason. */
type ReasonMutation = {
  mutate: (reason: string, options: { onSuccess: () => void }) => void
  isPending: boolean
  isError: boolean
  error: unknown
}

type Props = {
  title: string
  description: string
  /** What happens next, as an info banner. */
  note?: string
  submitLabel: string
  /** Fields of the action itself, above the reason. */
  children?: ReactNode
  /** Whether those are filled in. */
  isReady?: boolean
  variant?: 'primary' | 'destructive'
  mutation: ReasonMutation
  /** The banner of a failure that has words of its own (a 409, "done already"); undefined: the usual ones. */
  refusal?: (error: unknown) => string | undefined
  onDone?: () => void
  onClose: () => void
}

/** Owner only: an action that needs a reason (3–500 characters), which goes to the audit log. */
export function ReasonDialog({
  title,
  description,
  note,
  submitLabel,
  children,
  isReady = true,
  variant = 'destructive',
  mutation,
  refusal,
  onDone,
  onClose,
}: Props) {
  const [reason, setReason] = useState('')
  const trimmed = reason.trim()
  const isValid = isReady && trimmed.length >= MIN_REASON_LENGTH && trimmed.length <= MAX_REASON_LENGTH
  const errors = fieldErrors(mutation.error)

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (mutation.isPending || !isValid) return
    mutation.mutate(trimmed, {
      onSuccess: () => {
        onDone?.()
        onClose()
      },
    })
  }

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={520}>
      <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={title}>
        <DialogHeader title={title} onOpenChange={(open) => !open && onClose()} />
        <Text textWrap="pretty">{description}</Text>
        {note !== undefined && <Banner status="info" title={note} />}
        {mutation.isError && (
          <Banner
            status="error"
            title={
              refusal?.(mutation.error) ??
              // A 400 is about the reason only when it says so.
              mutationErrorTitle(
                mutation.error,
                errors.reason === undefined ? t('cook.action.failed') : t('cook.reason.invalid'),
                t('cook.action.failed'),
              )
            }
          />
        )}
        {children}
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
          <Button type="submit" label={submitLabel} variant={variant} isLoading={mutation.isPending} isDisabled={!isValid} />
        </HStack>
      </VStack>
    </Dialog>
  )
}
