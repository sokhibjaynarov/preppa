import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Dialog, DialogHeader } from '@astryxdesign/core/Dialog'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Selector } from '@astryxdesign/core/Selector'
import { Text } from '@astryxdesign/core/Text'
import { TextArea } from '@astryxdesign/core/TextArea'
import { useToast } from '@astryxdesign/core/Toast'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useBroadcasts, useSaveBroadcast, useSendBroadcast, useTestBroadcast } from '../../api/broadcasts.ts'
import { ApiError } from '../../api/client.ts'
import { BROADCAST_AUDIENCES, MAX_BROADCAST_LENGTH, type Broadcast, type BroadcastAudience } from '../../api/types.ts'
import { useAdminSession } from '../../auth/adminSessionContext.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { t } from '../../i18n/index.ts'
import { broadcastAudienceLabel } from '../../i18n/labels.ts'
import { keepUnsentText, readUnsentText, type SavedDraft } from './unsentText.ts'

/** The server has no test of exactly this text and audience: they were changed since, perhaps in another tab. */
const isNotTested = (error: unknown) => error instanceof ApiError && error.title === 'broadcast_not_tested'

function errorText(error: unknown): string {
  if (isNotTested(error)) return t('broadcasts.notTested')
  if (error instanceof ApiError && error.status === 409) return t('broadcasts.locked')
  if (error instanceof ApiError && error.status === 400) return t('broadcasts.invalid')
  return t('broadcasts.failed')
}

/** Cooks a send would reach, as the list last counted them; the save's own answer until the list has that audience. */
function recipientCount(saved: SavedDraft, list: Broadcast[] | undefined): number {
  return list?.find((item) => item.id === saved.id && item.audience === saved.audience)?.recipientCount ?? saved.recipientCount
}

type SendDialogProps = { saved: SavedDraft; isSending: boolean; onSend: () => void; onClose: () => void }

/**
 * The last question before the send. It asks the server for the number as it opens: a draft may be days old, and the
 * send goes to the cooks its audience covers now.
 */
function SendDialog({ saved, isSending, onSend, onClose }: SendDialogProps) {
  const list = useBroadcasts({ refetchOnMount: 'always' })
  const count = list.isFetchedAfterMount && !list.isError ? recipientCount(saved, list.data) : undefined

  return (
    <Dialog isOpen onOpenChange={(open) => !open && onClose()} purpose="form" width={480}>
      <VStack gap={4}>
        <DialogHeader title={t('broadcasts.confirmTitle')} onOpenChange={(open) => !open && onClose()} />
        <QueryView query={{ data: count, isError: list.isError, refetch: list.refetch }}>
          {(recipients) => <Text textWrap="pretty">{t('broadcasts.confirm', { count: recipients })}</Text>}
        </QueryView>
        <HStack gap={2} hAlign="end" wrap="wrap">
          <Button label={t('common.close')} variant="ghost" onClick={onClose} />
          <Button
            label={t('broadcasts.confirmSend')}
            variant="destructive"
            onClick={onSend}
            isLoading={isSending}
            isDisabled={count === undefined}
          />
        </HStack>
      </VStack>
    </Dialog>
  )
}

type Props = {
  draft: Broadcast | null
  /** Told whether the field holds a text the server does not have: opening a draft would drop it. */
  onUnsavedText: (isUnsaved: boolean) => void
}

/**
 * Draft → "Menga sinov" → send. "Send" opens only for the saved text that was tested: any edit of the text or the
 * audience after the test closes it again (the server checks the text's hash, and an audience change clears the test).
 */
export function BroadcastComposer({ draft, onUnsavedText }: Props) {
  const list = useBroadcasts()
  const save = useSaveBroadcast()
  const test = useTestBroadcast()
  const send = useSendBroadcast()
  const showToast = useToast()
  const { userId } = useAdminSession()
  const [start] = useState(() => (draft === null ? readUnsentText(userId) : { text: draft.text, audience: draft.audience, saved: draft }))
  const [text, setText] = useState(start?.text ?? '')
  const [audience, setAudience] = useState<BroadcastAudience>(start?.audience ?? 'all')
  const [saved, setSaved] = useState<SavedDraft | null>(start?.saved ?? null)
  // `tested` is the server's word that the saved text and audience were sent to the owner.
  const [tested, setTested] = useState<{ text: string; audience: BroadcastAudience } | null>(
    draft?.tested ? { text: draft.text, audience: draft.audience } : null,
  )
  const form = useRef<HTMLDivElement>(null)
  const textField = useRef<HTMLTextAreaElement>(null)

  useEffect(() => {
    if (draft === null) return
    form.current?.scrollIntoView({ block: 'start' })
    textField.current?.focus({ preventScroll: true })
  }, [draft])
  const [isConfirming, setIsConfirming] = useState(false)

  const trimmed = text.trim()
  const hasUnsavedText = trimmed !== '' && trimmed !== saved?.text
  useEffect(() => onUnsavedText(hasUnsavedText), [hasUnsavedText, onUnsavedText])
  useEffect(
    () => keepUnsentText(userId, hasUnsavedText ? { text, audience, saved } : null),
    [userId, hasUnsavedText, text, audience, saved],
  )
  const isDirty = saved === null || saved.text !== trimmed || saved.audience !== audience
  const isTested = !isDirty && tested !== null && tested.text === saved.text && tested.audience === saved.audience
  const failure = [save, test, send].find((mutation) => mutation.isError)

  function handleSave(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (save.isPending || trimmed === '' || !isDirty) return
    save.mutate(
      { id: saved?.id ?? null, text: trimmed, audience },
      {
        onSuccess: (result) => {
          setSaved({ id: result.id, recipientCount: result.recipientCount, text: trimmed, audience })
          // The server's test vouched for the other audience, and it does not come back with a second change.
          if (audience !== saved?.audience) setTested(null)
          showToast({ body: t('broadcasts.saved'), uniqueID: 'broadcast-saved' })
        },
      },
    )
  }

  function handleTest() {
    if (saved === null || isDirty || test.isPending) return
    const snapshot = { text: saved.text, audience: saved.audience }
    test.mutate(saved.id, {
      onSuccess: () => {
        setTested(snapshot)
        showToast({ body: t('broadcasts.testDone'), uniqueID: 'broadcast-tested' })
      },
    })
  }

  function handleSend() {
    if (saved === null || !isTested || send.isPending) return
    send.mutate(saved.id, {
      onSuccess: () => {
        showToast({ body: t('broadcasts.sendDone'), uniqueID: 'broadcast-sent' })
        setIsConfirming(false)
        setText('')
        setAudience('all')
        setSaved(null)
        setTested(null)
      },
      onError: (error) => {
        setIsConfirming(false)
        if (isNotTested(error)) setTested(null)
      },
    })
  }

  return (
    <VStack as="form" ref={form} gap={4} onSubmit={handleSave} aria-label={t('broadcasts.compose')} maxWidth={720}>
      <Heading level={2}>{t('broadcasts.compose')}</Heading>
      {failure && <Banner status="error" title={errorText(failure.error)} />}
      <TextArea
        ref={textField}
        label={t('broadcasts.text')}
        value={text}
        onChange={setText}
        maxLength={MAX_BROADCAST_LENGTH}
        htmlMaxLength={MAX_BROADCAST_LENGTH}
        rows={6}
        isRequired
        width="100%"
      />
      <Selector
        label={t('broadcasts.audience')}
        options={BROADCAST_AUDIENCES.map((value) => ({ value, label: broadcastAudienceLabel(value) }))}
        value={audience}
        onChange={(value) => setAudience(BROADCAST_AUDIENCES.find((candidate) => candidate === value) ?? 'all')}
        width="100%"
      />
      {saved !== null && (
        <Text color="secondary">{t('broadcasts.recipients', { count: recipientCount(saved, list.data) })}</Text>
      )}
      {!isTested && <Text color="secondary">{t('broadcasts.needsTest')}</Text>}
      <HStack gap={2} hAlign="end" wrap="wrap">
        <Button
          type="submit"
          label={t('broadcasts.save')}
          variant="secondary"
          isLoading={save.isPending}
          isDisabled={trimmed === '' || !isDirty}
        />
        <Button
          label={t('broadcasts.test')}
          variant="secondary"
          onClick={handleTest}
          isLoading={test.isPending}
          isDisabled={isDirty}
        />
        <Button label={t('broadcasts.send')} variant="primary" onClick={() => isTested && setIsConfirming(true)} isDisabled={!isTested} />
      </HStack>
      {isConfirming && saved !== null && (
        <SendDialog saved={saved} isSending={send.isPending} onSend={handleSend} onClose={() => setIsConfirming(false)} />
      )}
    </VStack>
  )
}
