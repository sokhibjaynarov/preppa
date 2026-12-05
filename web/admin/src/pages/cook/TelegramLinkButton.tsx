import { Button } from '@astryxdesign/core/Button'
import { HStack } from '@astryxdesign/core/Layout'
import { Text } from '@astryxdesign/core/Text'
import { t } from '../../i18n/index.ts'

/** "Telegram'da yozish": opens the cook's chat in a new tab; without a link (support, no username) it is off with a hint. */
export function TelegramLinkButton({ link }: { link: string | null }) {
  if (link === null) {
    return (
      <HStack gap={2} vAlign="center">
        <Button label={t('cook.telegramWrite')} variant="secondary" isDisabled />
        <Text type="supporting">{t('cook.telegramWrite.none')}</Text>
      </HStack>
    )
  }

  return <Button label={t('cook.telegramWrite')} variant="secondary" href={link} target="_blank" rel="noopener noreferrer" />
}
