import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import { MetadataList, MetadataListItem } from '@astryxdesign/core/MetadataList'
import { Text } from '@astryxdesign/core/Text'
import type { CookDetail } from '../../api/types.ts'
import {
  formatDateTime,
  formatInstantDate,
  formatMoney,
  formatNumber,
  orDash,
} from '../../format/format.ts'
import { t } from '../../i18n/index.ts'

type Props = {
  cook: CookDetail
  /** Support reads the notes here; the owner edits them in the form. */
  hasNotes: boolean
}

export function CookFacts({ cook, hasNotes }: Props) {
  return (
    <VStack gap={4} as="section" aria-labelledby="cook-profile-heading">
      <Heading level={3} accessibilityLevel={2} id="cook-profile-heading">
        {t('cook.profile')}
      </Heading>
      <MetadataList columns="multi" orientation="vertical" label={{ position: 'top' }}>
        <MetadataListItem label={t('cook.field.phone')}>{orDash(cook.phone)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.district')}>{orDash(cook.district)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.createdAt')}>{formatInstantDate(cook.createdAt)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.source')}>{orDash(cook.source)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.plan')}>{cook.planName ?? t('cooks.noPlan')}</MetadataListItem>
        <MetadataListItem label={t('cook.field.trialEndsAt')}>{formatInstantDate(cook.trialEndsAt)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.lastActivity')}>{formatDateTime(cook.lastActivity)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.orders7Days')}>{formatNumber(cook.orders7Days)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.streak')}>{formatNumber(cook.activeStreak)}</MetadataListItem>
        <MetadataListItem label={t('cook.field.debt')}>{formatMoney(cook.platformDebt)}</MetadataListItem>
      </MetadataList>
      {hasNotes && (
        <VStack gap={1}>
          <Text type="label" weight="semibold">
            {t('cook.field.notes')}
          </Text>
          <Text color={cook.notes ? 'primary' : 'secondary'} textWrap="pretty">
            {cook.notes ?? t('cook.noNotes')}
          </Text>
        </VStack>
      )}
    </VStack>
  )
}
