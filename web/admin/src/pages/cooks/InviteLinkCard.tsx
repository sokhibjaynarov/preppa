import { Button } from '@astryxdesign/core/Button'
import { Card } from '@astryxdesign/core/Card'
import { Heading } from '@astryxdesign/core/Heading'
import { useClipboard } from '@astryxdesign/core/hooks'
import { Icon } from '@astryxdesign/core/Icon'
import { HStack, StackItem, VStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import type { InviteResponse } from '../../api/types.ts'
import { formatDateTime } from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

type Props = {
  invite: InviteResponse
  onClose: () => void
}

/** The one-time cook invite link with a copy button. */
export function InviteLinkCard({ invite, onClose }: Props) {
  const { copy, isCopied } = useClipboard({ announce: t('invite.copied') })

  return (
    <Card>
      <VStack gap={3}>
        <Heading level={4} accessibilityLevel={2}>
          {t('invite.title')}
        </Heading>
        <HStack gap={2} vAlign="end" wrap="wrap">
          <StackItem size="fill">
            <TextInput label={t('invite.link')} value={invite.link} isReadOnly width="100%" />
          </StackItem>
          <Button
            label={isCopied ? t('invite.copied') : t('invite.copy')}
            icon={<Icon icon={isCopied ? 'checkDouble' : 'copy'} />}
            variant="primary"
            onClick={() => void copy(invite.link)}
          />
          <Button label={t('invite.close')} variant="ghost" onClick={onClose} />
        </HStack>
        <Text type="supporting" color="secondary">
          {t('invite.expires', { date: formatDateTime(invite.expiresAt) })}
        </Text>
      </VStack>
    </Card>
  )
}
