import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type { CookSettings, CookSettingsInput, Language } from '../../api/types.ts'
import { date } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, Check, ErrorText, Field, FieldRow, Loading, PhotoInput, Screen, Section, Select, Status, TextArea } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useSave, useSettings } from '../queries.ts'
import { useApi } from '../routes.ts'

const days = [1, 2, 3, 4, 5, 6, 7] as const
const hhmm = (value: string | null) => (value ? value.slice(0, 5) : '')

function BotProfile({ settings }: { settings: CookSettings }) {
  const api = useApi()
  const [name, setName] = useState(settings.displayName)
  const [description, setDescription] = useState('')
  const [done, setDone] = useState(false)
  const save = useSave(
    () => api.patch('/api/cook/bot-profile', { name: name.trim(), description: description.trim() || null }),
    [keys.settings],
    () => setDone(true),
  )

  return (
    <Section title={t('botTitle')}>
      {settings.bot && (
        <p className="mb-2 text-sm text-tg-hint">
          @{settings.bot.username} · {settings.bot.status}
        </p>
      )}
      <Field label={t('botName')} value={name} maxLength={64} onChange={(event) => setName(event.target.value)} />
      <TextArea label={t('botDescription')} value={description} onChange={setDescription} />
      <ErrorText error={save.error} />
      <Status text={done ? t('saved') : null} />
      <Button onClick={() => save.mutate(undefined)} busy={save.isPending}>
        {t('saveBot')}
      </Button>
    </Section>
  )
}

function SettingsForm({ settings }: { settings: CookSettings }) {
  const api = useApi()
  const client = useQueryClient()
  const [workDays, setWorkDays] = useState<number[]>(settings.workDays)
  const [deadline, setDeadline] = useState(hhmm(settings.defaultDeadline))
  const [from, setFrom] = useState(hhmm(settings.defaultDeliveryFrom))
  const [to, setTo] = useState(hhmm(settings.defaultDeliveryTo))
  const [card, setCard] = useState(settings.cardNumber ?? '')
  const [holder, setHolder] = useState(settings.cardHolder ?? '')
  const [creditAllowed, setCreditAllowed] = useState(settings.creditAllowed)
  const [creditBlock, setCreditBlock] = useState(settings.creditBlock)
  const [language, setLanguage] = useState<Language>(settings.language)
  const [notifyEachOrder, setNotifyEachOrder] = useState(settings.notifyEachOrder)
  const [debtReminders, setDebtReminders] = useState(settings.debtRemindersEnabled)
  const [deliveryFee, setDeliveryFee] = useState(settings.defaultDeliveryFeeSet ? String(settings.defaultDeliveryFee) : '')

  const input = (): CookSettingsInput => ({
    workDays: days.filter((day) => workDays.includes(day)),
    defaultDeadline: deadline || null,
    defaultDeliveryFrom: from || null,
    defaultDeliveryTo: to || null,
    cardNumber: card.trim() || null,
    cardHolder: holder.trim() || null,
    creditAllowed,
    creditBlock,
    language,
    notifyEachOrder,
    debtRemindersEnabled: debtReminders,
    // Empty = not answered yet: not sent, so the start checklist's step stays open. 0 (free delivery) is an answer.
    defaultDeliveryFee: deliveryFee.trim() === '' ? undefined : (toNumber(deliveryFee) ?? 0),
  })

  const save = useSave(() => api.put<CookSettings>('/api/cook/settings', input()), [keys.settings])
  const photo = useSave(
    (file: File) => api.upload<CookSettings>('/api/cook/photo', file),
    [],
    (saved) => client.setQueryData(keys.settings, saved),
  )
  const native = useMainButton({ text: t('save'), onClick: () => save.mutate(undefined), loading: save.isPending })
  const subscription = `sub_${settings.subscription.status}` as MessageKey

  return (
    <>
      <Section>
        <PhotoInput label={t('photo')} url={settings.photoUrl} alt={settings.displayName} onFile={(file) => photo.mutate(file)} busy={photo.isPending} />
        <ErrorText error={photo.error} />
      </Section>
      <form
        onSubmit={(event) => {
          event.preventDefault()
          save.mutate(undefined)
        }}
      >
        <Section title={t('workDays')}>
          <div className="flex flex-wrap gap-x-3 gap-y-1">
            {days.map((day) => (
              <Check
                key={day}
                label={t(`day${day}`)}
                checked={workDays.includes(day)}
                onChange={(checked) => setWorkDays(checked ? [...workDays, day] : workDays.filter((value) => value !== day))}
              />
            ))}
          </div>
          <Field label={t('defaultDeadline')} type="time" value={deadline} onChange={(event) => setDeadline(event.target.value)} />
          <FieldRow columns={2}>
            <Field label={t('defaultDeliveryFrom')} type="time" value={from} onChange={(event) => setFrom(event.target.value)} />
            <Field label={t('defaultDeliveryTo')} type="time" value={to} onChange={(event) => setTo(event.target.value)} />
          </FieldRow>
          <Field
            label={t('defaultDeliveryFee')}
            inputMode="numeric"
            hint={t('defaultDeliveryFeeHint')}
            value={deliveryFee}
            onChange={(event) => setDeliveryFee(event.target.value)}
          />
        </Section>
        <Section title={t('payment')}>
          <Field label={t('cardNumber')} inputMode="numeric" autoComplete="off" value={card} onChange={(event) => setCard(event.target.value)} />
          <Field label={t('cardHolder')} value={holder} onChange={(event) => setHolder(event.target.value)} />
          <Check label={t('creditAllowed')} checked={creditAllowed} onChange={setCreditAllowed} />
          <Check label={t('creditBlock')} checked={creditBlock} onChange={setCreditBlock} disabled={!creditAllowed} />
          <Select
            label={t('language')}
            value={language}
            onChange={(event) => setLanguage(event.target.value as Language)}
            options={[
              { value: 'uz', label: t('lang_uz') },
              { value: 'ru', label: t('lang_ru') },
            ]}
          />
        </Section>
        <Section title={t('notifications')}>
          <Check label={t('notifyEachOrder')} checked={notifyEachOrder} onChange={setNotifyEachOrder} />
          <small className="text-[13px] text-tg-hint">{t('notifyEachOrderHint')}</small>
          <Check label={t('debtReminders')} checked={debtReminders} onChange={setDebtReminders} />
          <small className="text-[13px] text-tg-hint">{t('debtRemindersHint')}</small>
        </Section>
        <ErrorText error={save.error} />
        <Status text={save.isSuccess ? t('saved') : null} />
        {!native && (
          <Button variant="primary" type="submit" busy={save.isPending}>
            {t('save')}
          </Button>
        )}
      </form>
      <BotProfile settings={settings} />
      <Section title={t('subscription')}>
        <p>{t(subscription)}</p>
        {settings.subscription.trialEndsAt && settings.subscription.status === 'trial' && (
          <p className="mb-2 text-sm text-tg-hint">{t('trialEnds', { date: date(settings.subscription.trialEndsAt.slice(0, 10)) })}</p>
        )}
        {settings.subscription.planName && <p>{settings.subscription.planName}</p>}
      </Section>
    </>
  )
}

/** Sozlamalar (SPEC "Oshpaz paneli" 10). */
export function SettingsScreen() {
  const settings = useSettings()
  return (
    <Screen title={t('settingsTitle')}>
      {settings.isPending && <Loading />}
      <ErrorText error={settings.error} onRetry={() => void settings.refetch()} />
      {settings.data && <SettingsForm settings={settings.data} />}
    </Screen>
  )
}
