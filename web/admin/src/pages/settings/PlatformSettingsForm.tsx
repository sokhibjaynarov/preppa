import { Banner } from '@astryxdesign/core/Banner'
import { Button } from '@astryxdesign/core/Button'
import { CheckboxList, CheckboxListItem } from '@astryxdesign/core/CheckboxList'
import { Heading } from '@astryxdesign/core/Heading'
import { HStack, VStack } from '@astryxdesign/core/Layout'
import { NumberInput } from '@astryxdesign/core/NumberInput'
import { Text } from '@astryxdesign/core/Text'
import { TextInput } from '@astryxdesign/core/TextInput'
import { useToast } from '@astryxdesign/core/Toast'
import { useState, type FormEvent } from 'react'
import { usePlatformSettings, useSavePlatformSettings } from '../../api/settings.ts'
import { MAX_DUE_DAYS, MAX_TRIAL_DAYS, type PlatformSettings } from '../../api/types.ts'
import { PageLoading } from '../../components/PageLoading.tsx'
import { QueryError } from '../../components/QueryError.tsx'
import { t, type MessageKey } from '../../i18n/index.ts'
import { errorStatus, fieldErrors, mutationErrorTitle } from '../cook/mutationErrors.ts'

const WEEKDAYS = [1, 2, 3, 4, 5, 6, 7] as const
const TIME_PATTERN = /^([01]\d|2[0-3]):[0-5]\d$/

/** Trial length, invoice term, nightly report time and the work days a new cook starts with. */
export function PlatformSettingsForm() {
  const settings = usePlatformSettings()
  if (settings.isPending) return <PageLoading />
  if (settings.isError) return <QueryError onRetry={() => void settings.refetch()} />
  return <PlatformSettingsFields initial={settings.data} />
}

function inRange(value: number | undefined, max: number): value is number {
  return value !== undefined && Number.isInteger(value) && value >= 1 && value <= max
}

function PlatformSettingsFields({ initial }: { initial: PlatformSettings }) {
  const save = useSavePlatformSettings()
  const showToast = useToast()
  const [trialDays, setTrialDays] = useState<number | undefined>(initial.trialDays)
  const [dueDays, setDueDays] = useState<number | undefined>(initial.invoiceDueDays)
  const [time, setTime] = useState(initial.nightlyReportTime)
  const [days, setDays] = useState<string[]>(initial.defaultWorkDays.map(String))
  const [local, setLocal] = useState<Record<string, string>>({})
  const errors = { ...fieldErrors(save.error), ...local }

  function handleSubmit(event: FormEvent<HTMLElement>) {
    event.preventDefault()
    if (save.isPending) return
    const problems: Record<string, string> = {}
    if (!inRange(trialDays, MAX_TRIAL_DAYS)) problems.trialDays = t('platformSettings.trialDaysRange')
    if (!inRange(dueDays, MAX_DUE_DAYS)) problems.invoiceDueDays = t('platformSettings.invoiceDueDaysRange')
    if (!TIME_PATTERN.test(time.trim())) problems.nightlyReportTime = t('platformSettings.nightlyReportTimeFormat')
    if (days.length === 0) problems.defaultWorkDays = t('platformSettings.workDaysRequired')
    setLocal(problems)
    if (!inRange(trialDays, MAX_TRIAL_DAYS) || !inRange(dueDays, MAX_DUE_DAYS) || Object.keys(problems).length > 0) return
    save.mutate(
      {
        trialDays,
        invoiceDueDays: dueDays,
        nightlyReportTime: time.trim(),
        defaultWorkDays: days.map(Number).sort((a, b) => a - b),
      },
      { onSuccess: () => showToast({ body: t('platformSettings.saved'), uniqueID: 'platform-settings-saved' }) },
    )
  }

  return (
    <VStack as="form" gap={4} onSubmit={handleSubmit} aria-label={t('platformSettings.title')} maxWidth={560}>
      <Heading level={2}>{t('platformSettings.title')}</Heading>
      <Text color="secondary" textWrap="pretty">
        {t('platformSettings.description')}
      </Text>
      {save.isError && (
        <Banner status="error" title={mutationErrorTitle(save.error, t('platformSettings.invalid'), t('platformSettings.failed'))} />
      )}
      <NumberInput
        label={t('platformSettings.trialDays')}
        value={trialDays}
        onChange={setTrialDays}
        isIntegerOnly
        status={errorStatus(errors.trialDays)}
        width={280}
      />
      <NumberInput
        label={t('platformSettings.invoiceDueDays')}
        description={t('platformSettings.invoiceDueDaysHint')}
        value={dueDays}
        onChange={setDueDays}
        isIntegerOnly
        status={errorStatus(errors.invoiceDueDays)}
        width={280}
      />
      <TextInput
        label={t('platformSettings.nightlyReportTime')}
        description={t('platformSettings.nightlyReportTimeHint')}
        value={time}
        onChange={setTime}
        inputMode="numeric"
        autoComplete="off"
        status={errorStatus(errors.nightlyReportTime)}
        width={200}
      />
      <CheckboxList
        label={t('platformSettings.defaultWorkDays')}
        value={days}
        onChange={setDays}
        status={errorStatus(errors.defaultWorkDays)}
      >
        {WEEKDAYS.map((day) => (
          <CheckboxListItem key={day} value={String(day)} label={t(`weekday.${day}` satisfies MessageKey)} />
        ))}
      </CheckboxList>
      <HStack>
        <Button type="submit" label={t('platformSettings.save')} variant="primary" isLoading={save.isPending} />
      </HStack>
    </VStack>
  )
}
