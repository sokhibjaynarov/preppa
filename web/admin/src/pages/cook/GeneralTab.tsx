import { Heading } from '@astryxdesign/core/Heading'
import { VStack } from '@astryxdesign/core/Layout'
import type { CookDetail } from '../../api/types.ts'
import { useIsOwner } from '../../auth/adminSessionContext.ts'
import { t } from '../../i18n/index.ts'
import { CookEditForm } from './CookEditForm.tsx'
import { CookFacts } from './CookFacts.tsx'
import { ExtendTrialForm } from './ExtendTrialForm.tsx'
import { HandoverCard } from './HandoverCard.tsx'

type Props = {
  cook: CookDetail
  focusHandover: boolean
  onHandoverFocused: () => void
}

/** "Umumiy": profile facts for everyone; the owner also edits and extends the trial. */
export function GeneralTab({ cook, focusHandover, onHandoverFocused }: Props) {
  const isOwner = useIsOwner()

  return (
    <VStack gap={8}>
      <HandoverCard cook={cook} focusRequested={focusHandover} onFocused={onHandoverFocused} />
      <CookFacts cook={cook} hasNotes={!isOwner} />
      {isOwner && (
        <VStack gap={4} as="section" aria-labelledby="cook-edit-heading" maxWidth={640}>
          <Heading level={3} accessibilityLevel={2} id="cook-edit-heading">
            {t('cook.edit.title')}
          </Heading>
          <CookEditForm key={cook.id} cook={cook} />
          {/* A cook with no owner has no trial yet: it starts when the cook is handed over. */}
          {cook.status === 'trial' && cook.hasOwner && <ExtendTrialForm cookId={cook.id} trialEndsAt={cook.trialEndsAt} />}
        </VStack>
      )}
    </VStack>
  )
}
