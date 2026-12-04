import { Avatar } from '@astryxdesign/core/Avatar'
import { Badge } from '@astryxdesign/core/Badge'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { Link } from '@astryxdesign/core/Link'
import type { CookDetail } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { cookStatusLabel, cookStatusVariant } from '../../i18n/labels.ts'

export function CookHeader({ cook }: { cook: CookDetail }) {
  return (
    <HStack gap={4} vAlign="center" wrap="wrap">
      <Avatar src={cook.photoUrl ?? undefined} name={cook.name} size="lg" tooltip={false} />
      <VStack gap={2}>
        <HStack gap={3} vAlign="center" wrap="wrap">
          <Heading level={1}>{cook.name}</Heading>
          <Badge variant={cookStatusVariant(cook.status)} label={cookStatusLabel(cook.status)} />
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
      </VStack>
    </HStack>
  )
}
