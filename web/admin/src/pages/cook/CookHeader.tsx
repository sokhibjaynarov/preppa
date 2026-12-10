import { Avatar } from '@astryxdesign/core/Avatar'
import { Badge } from '@astryxdesign/core/Badge'
import { Button } from '@astryxdesign/core/Button'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import { useState } from 'react'
import type { CookDetail } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel, cookStatusVariant } from '../../i18n/labels.ts'
import { OwnerlessBadge } from '../cooks/OwnerlessBadge.tsx'
import { BlockDialog } from './BlockDialog.tsx'
import { HANDOVER_CARD_ID, HANDOVER_PHONE_ID } from './HandoverCard.tsx'
import { ImpersonateDialog } from './ImpersonateDialog.tsx'
import { TelegramLinkButton } from './TelegramLinkButton.tsx'

type OpenDialog = 'impersonate' | 'block' | 'unblock' | 'release' | null

export function CookHeader({ cook }: { cook: CookDetail }) {
  const isOwner = useIsOwner()
  const [dialog, setDialog] = useState<OpenDialog>(null)
  const isBlocked = cook.status === 'suspended'

  /** The "Topshirish" card is on the Umumiy tab: bring it into view and start at its phone field. */
  function showHandover() {
    document.getElementById(HANDOVER_CARD_ID)?.scrollIntoView({ behavior: 'smooth', block: 'start' })
    document.getElementById(HANDOVER_PHONE_ID)?.focus()
  }

  return (
    <HStack gap={4} vAlign="center" wrap="wrap">
      <Avatar src={cook.photoUrl ?? undefined} name={cook.name} size="lg" tooltip={false} />
      <VStack gap={2}>
        <HStack gap={3} vAlign="center" wrap="wrap">
          <Heading level={1}>{cook.name}</Heading>
          <Badge variant={cookStatusVariant(cook.status)} label={cookStatusLabel(cook.status)} />
          {!cook.hasOwner && <OwnerlessBadge />}
        </HStack>
        <HStack gap={4} wrap="wrap">
          {cook.telegramUsername && (
            <Link href={`https://t.me/${cook.telegramUsername}`} isExternalLink>
              {t('cook.telegram', { username: cook.telegramUsername })}
            </Link>
          )}
          {cook.botUsername && (
            <Link href={`https://t.me/${cook.botUsername}`} isExternalLink>
              {t('cook.bot', { username: cook.botUsername })}
            </Link>
          )}
        </HStack>
        <HStack gap={2} vAlign="center" wrap="wrap" role="group" aria-label={t('cook.actions')}>
          <Button label={t('cook.impersonate')} onClick={() => setDialog('impersonate')} />
          {isOwner && !cook.hasOwner && (
            <Button label={t('cook.handover.button')} variant="primary" onClick={showHandover} />
          )}
          <TelegramLinkButton link={cook.telegramLink} />
          {isOwner && cook.hasOwner && (
            <Button label={t('cook.release.button')} variant="secondary" onClick={() => setDialog('release')} />
          )}
          {isOwner && (
            <Button
              label={isBlocked ? t('cook.unblock') : t('cook.block')}
              variant={isBlocked ? 'secondary' : 'destructive'}
              onClick={() => setDialog(isBlocked ? 'unblock' : 'block')}
            />
          )}
        </HStack>
      </VStack>
      {dialog === 'impersonate' && <ImpersonateDialog cook={cook} onClose={() => setDialog(null)} />}
      {isOwner && (dialog === 'block' || dialog === 'unblock' || dialog === 'release') && (
        <BlockDialog cook={cook} mode={dialog} onClose={() => setDialog(null)} />
      )}
    </HStack>
  )
}
