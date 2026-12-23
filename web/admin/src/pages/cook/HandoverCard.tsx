import { AlertDialog } from '@astryxdesign/core/AlertDialog'
import { Badge } from '@astryxdesign/core/Badge'
import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { Card } from '@astryxdesign/core/Card'
import { Heading } from '@astryxdesign/core/Heading'
import { useClipboard } from '@astryxdesign/core/hooks'
import { Icon } from '@astryxdesign/core/Icon'
import { HStack, StackItem, VStack } from '@astryxdesign/core/Layout'
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useEffect, useRef, useState, type FormEvent } from 'react'
import { useAudit } from '../../api/audit.ts'
import { ApiError } from '../../api/client.ts'
import { useCookHandover, useCreateHandover, useRevokeHandover } from '../../api/cooks.ts'
import type { CookDetail, HandoverLinkResponse, HandoverState } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { QueryView } from '../../components/QueryView.tsx'
import { formatDateTime, orDash } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'
import { auditActionLabel } from '../../i18n/labels.ts'
import { OwnerlessBadge } from '../cooks/OwnerlessBadge.tsx'
import { errorStatus, fieldErrors } from './mutationErrors.ts'

const HANDOVER_CARD_ID = 'handover-card'
const HANDOVER_PHONE_ID = 'handover-phone'

type Props = {
  cook: CookDetail
  focusRequested: boolean
  onFocused: () => void
}

/**
 * "Topshirish" (cook handover PR2, designs 03a, 03, 06): an ownerless cook gets a one-time link; the link is shown
 * once, from the creating answer, and kept in memory only. A handed-over cook shows who took it, when and from whom.
 */
export function HandoverCard({ cook, focusRequested, onFocused }: Props) {
  const { data, isError, refetch } = useCookHandover(cook.id)
  const isRetried = useRef(false)

  // The header's button brings the card into view and starts at its phone field; a card without one (its state did not
  // load, or the new link is on screen) starts at its first button. A retry goes on to the field it was pressed for.
  useEffect(() => {
    if (!(focusRequested || isRetried.current) || (data === undefined && !isError)) return
    const card = document.getElementById(HANDOVER_CARD_ID)
    card?.scrollIntoView({ behavior: 'smooth', block: 'start' })
    const target = document.getElementById(HANDOVER_PHONE_ID) ?? card?.querySelector('button')
    target?.focus()
    isRetried.current = false
    onFocused()
  }, [focusRequested, data, isError, onFocused])

  // For a cook with an owner this is only a note about the past: nothing waits for it, so a failed read says nothing.
  if (cook.hasOwner) {
    return data?.state === 'used' ? <HandedOver cook={cook} state={data} /> : null
  }

  function retry() {
    isRetried.current = data === undefined
    return refetch()
  }

  return (
    <Card>
      <VStack gap={4} as="section" aria-labelledby="handover-heading" id={HANDOVER_CARD_ID}>
        <HStack gap={2} vAlign="center">
          <Heading level={3} accessibilityLevel={2} id="handover-heading">
            {t('cook.handover.title')}
          </Heading>
          <OwnerlessBadge />
        </HStack>
        <QueryView query={{ data, isError, refetch: retry }}>
          {(state) => <Ownerless cook={cook} state={state} />}
        </QueryView>
      </VStack>
    </Card>
  )
}

function Ownerless({ cook, state }: { cook: CookDetail; state: HandoverState }) {
  const isOwner = useIsOwner()
  const create = useCreateHandover(cook.id)
  const revoke = useRevokeHandover(cook.id)
  const showToast = useToast()
  const [phone, setPhone] = useState('')
  const [created, setCreated] = useState<HandoverLinkResponse | null>(null)
  const [isRevoking, setIsRevoking] = useState(false)
  const { copy, isCopied } = useClipboard({ announce: t('cook.handover.copied') })

  // The link in memory belongs to the open invite only: after a revoke or an acceptance it is gone.
  const shownLink = created !== null && state.state === 'open' && state.inviteId === created.inviteId ? created : null
  const phoneError = fieldErrors(create.error).expectedPhone !== undefined ? t('cook.handover.phoneInvalid') : undefined

  function handleCreate(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (create.isPending) return
    const trimmed = phone.trim()
    create.mutate(trimmed === '' ? null : trimmed, {
      onSuccess: (answer) => {
        setCreated(answer)
        setPhone('')
      },
    })
  }

  /** The phone field goes with every new link: a replacement is bound to a phone only when it is given again. */
  function createForm(label: string) {
    return (
      <VStack as="form" gap={3} onSubmit={handleCreate} maxWidth={480} aria-label={label}>
        <TextInput
          id={HANDOVER_PHONE_ID}
          label={t('cook.handover.phone')}
          description={t('cook.handover.phoneHint')}
          value={phone}
          onChange={setPhone}
          inputMode="tel"
          autoComplete="off"
          status={errorStatus(phoneError)}
          width="100%"
        />
        <HStack>
          <Button type="submit" variant="primary" label={label} isLoading={create.isPending} />
        </HStack>
      </VStack>
    )
  }

  return (
    <>
      <Text textWrap="pretty">
        {shownLink
          ? t('cook.handover.howItWorks')
          : cook.botUsername
            ? t('cook.handover.descriptionWithBot', { bot: `@${cook.botUsername}` })
            : t('cook.handover.description')}
      </Text>

      {create.isError && phoneError === undefined && (
        <Banner
          status="error"
          title={create.error instanceof ApiError && create.error.status === 409 ? t('cook.handover.hasOwner') : t('cook.handover.createFailed')}
        />
      )}
      {revoke.isError && <Banner status="error" title={t('cook.handover.revokeFailed')} />}

      {shownLink ? (
        <VStack gap={3}>
          <HStack gap={2} vAlign="end" wrap="wrap">
            <StackItem size="fill">
              <TextInput label={t('cook.handover.link')} value={shownLink.link} isReadOnly width="100%" />
            </StackItem>
            <Button
              label={isCopied ? t('cook.handover.copied') : t('cook.handover.copy')}
              icon={<Icon icon={isCopied ? 'checkDouble' : 'copy'} />}
              variant="primary"
              onClick={() => void copy(shownLink.link)}
            />
            <Button label={t('cook.handover.revoke')} variant="destructive" onClick={() => setIsRevoking(true)} />
          </HStack>
          <OpenMeta state={state} />
          <Banner status="info" title={t('cook.handover.onlyOnce')} />
        </VStack>
      ) : state.state === 'open' ? (
        <VStack gap={3}>
          <OpenMeta state={state} />
          <Text color="secondary" textWrap="pretty">
            {t('cook.handover.hiddenLink')}
          </Text>
          {isOwner && (
            <HStack gap={2} wrap="wrap">
              <Button label={t('cook.handover.revoke')} variant="destructive" onClick={() => setIsRevoking(true)} />
            </HStack>
          )}
          {isOwner && createForm(t('cook.handover.replace'))}
        </VStack>
      ) : (
        <VStack gap={3}>
          {state.state === 'expired' && state.expiresAt && (
            <Text color="secondary">{t('cook.handover.expired', { date: formatDateTime(state.expiresAt) })}</Text>
          )}
          {isOwner && createForm(t('cook.handover.create'))}
        </VStack>
      )}

      {isRevoking && state.inviteId !== null && (
        <AlertDialog
          isOpen
          onOpenChange={(open) => !open && setIsRevoking(false)}
          title={t('cook.handover.revokeTitle')}
          description={t('cook.handover.revokeConfirm')}
          actionLabel={t('cook.handover.revoke')}
          cancelLabel={t('common.close')}
          isActionLoading={revoke.isPending}
          onAction={() =>
            revoke.mutate(state.inviteId!, {
              onSuccess: () => {
                setCreated(null)
                showToast({ body: t('cook.handover.revokeDone'), uniqueID: 'handover-revoked' })
              },
              onSettled: () => setIsRevoking(false),
            })
          }
        />
      )}
    </>
  )
}

/** "Yaratildi … · Amal qiladi … gacha · Ochilmagan" (design 03). */
function OpenMeta({ state }: { state: HandoverState }) {
  return (
    <HStack gap={3} wrap="wrap">
      <Text type="supporting" color="secondary">
        {t('cook.handover.created', { date: formatDateTime(state.createdAt), name: orDash(state.createdByName) })}
      </Text>
      <Text type="supporting" color="secondary">
        {t('cook.handover.expires', { date: formatDateTime(state.expiresAt) })}
      </Text>
      <Text type="supporting" color="secondary">
        {t('cook.handover.notOpened')}
      </Text>
      {state.expectedPhone && (
        <Text type="supporting" color="secondary">
          {t('cook.handover.forPhone', { phone: state.expectedPhone })}
        </Text>
      )}
    </HStack>
  )
}

/** Design 06: who took the cook, when, from whom; the cook's audit trail as its history. */
function HandedOver({ cook, state }: { cook: CookDetail; state: HandoverState }) {
  const audit = useAudit({ cookId: cook.id })
  const owner = state.usedByUsername ? `${orDash(state.usedByName)} (@${state.usedByUsername})` : orDash(state.usedByName)

  return (
    <Card>
      <VStack gap={4} as="section" aria-labelledby="handover-heading">
        <HStack gap={2} vAlign="center">
          <Heading level={3} accessibilityLevel={2} id="handover-heading">
            {t('cook.handover.doneTitle')}
          </Heading>
          <Badge variant="success" label={t('cook.handover.done')} />
        </HStack>
        <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
          <MetadataListItem label={t('cook.handover.owner')}>{owner}</MetadataListItem>
          <MetadataListItem label={t('cook.handover.ownerPhone')}>{orDash(cook.phone)}</MetadataListItem>
          <MetadataListItem label={t('cook.handover.usedAt')}>{formatDateTime(state.usedAt)}</MetadataListItem>
          <MetadataListItem label={t('cook.handover.by')}>{orDash(state.createdByName)}</MetadataListItem>
          <MetadataListItem label={t('cook.handover.bot')}>
            {cook.botUsername ? `@${cook.botUsername}` : t('cook.handover.noBot')}
          </MetadataListItem>
        </MetadataList>
        <VStack gap={1} as="section" aria-label={t('cook.handover.history')}>
          <Text type="label" weight="semibold">
            {t('cook.handover.history')}
          </Text>
          <QueryView query={audit}>
            {(page) =>
              [...page.items].reverse().map((entry) => (
                <Text key={entry.id} type="supporting" color="secondary">
                  {`${formatDateTime(entry.createdAt)} — ${entry.actorName ?? entry.courierName ?? '—'}: ${auditActionLabel(entry.action)}`}
                </Text>
              ))
            }
          </QueryView>
        </VStack>
        <Text type="supporting" color="secondary" textWrap="pretty">
          {t('cook.handover.impersonationNote')}
        </Text>
      </VStack>
    </Card>
  )
}
