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
import { useSaveBroadcast, useSendBroadcast, useTestBroadcast } from '../../api/broadcasts.ts'
import { ApiError } from '../../api/client.ts'
import { BROADCAST_AUDIENCES, MAX_BROADCAST_LENGTH, type Broadcast, type BroadcastAudience } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { broadcastAudienceLabel } from '../../i18n/labels.ts'

type Saved = { id: number; recipientCount: number; text: string; audience: BroadcastAudience }

function errorText(error: unknown): string {
  if (error instanceof ApiError && error.status === 409) return t('broadcasts.locked')
  if (error instanceof ApiError && error.status === 400) return t('broadcasts.invalid')
  return t('broadcasts.failed')
}

/**
 * Draft → "Menga sinov" → send. "Send" opens only for the saved text that was tested: any edit of the text or the
 * audience after the test closes it again (the server checks the text's hash, and an audience change clears the test).
 */
export function BroadcastComposer({ draft }: { draft: Broadcast | null }) {
  const save = useSaveBroadcast()
  const test = useTestBroadcast()
  const send = useSendBroadcast()
  const showToast = useToast()
  const [text, setText] = useState(draft?.text ?? '')
  const [audience, setAudience] = useState<BroadcastAudience>(draft?.audience ?? 'all')
  const [saved, setSaved] = useState<Saved | null>(
    draft === null ? null : { id: draft.id, recipientCount: draft.recipientCount, text: draft.text, audience: draft.audience },
  )
  // `tested` is the server's word that the saved text and audience were sent to the owner.
  const [tested, setTested] = useState<{ text: string; audience: BroadcastAudience } | null>(
    draft?.tested ? { text: draft.text, audience: draft.audience } : null,
  )
  const form = useRef<HTMLDivElement>(null)

  useEffect(() => {
    if (draft !== null) form.current?.scrollIntoView({ block: 'start' })
  }, [draft])
  const [isConfirming, setIsConfirming] = useState(false)

  const trimmed = text.trim()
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
      onError: () => setIsConfirming(false),
    })
  }

  return (
    <VStack as="form" ref={form} gap={4} onSubmit={handleSave} aria-label={t('broadcasts.compose')} maxWidth={720}>
      <Heading level={2}>{t('broadcasts.compose')}</Heading>
      {failure && <Banner status="error" title={errorText(failure.error)} />}
      <TextArea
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
      {saved !== null && <Text color="secondary">{t('broadcasts.recipients', { count: saved.recipientCount })}</Text>}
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
        <Dialog isOpen onOpenChange={(open) => !open && setIsConfirming(false)} purpose="form" width={480}>
          <VStack gap={4}>
            <DialogHeader title={t('broadcasts.confirmTitle')} onOpenChange={(open) => !open && setIsConfirming(false)} />
            <Text textWrap="pretty">{t('broadcasts.confirm', { count: saved.recipientCount })}</Text>
            <HStack gap={2} hAlign="end">
              <Button label={t('common.close')} variant="ghost" onClick={() => setIsConfirming(false)} />
              <Button
                label={t('broadcasts.confirmSend')}
                variant="destructive"
                onClick={handleSend}
                isLoading={send.isPending}
              />
            </HStack>
          </VStack>
        </Dialog>
      )}
    </VStack>
  )
}
