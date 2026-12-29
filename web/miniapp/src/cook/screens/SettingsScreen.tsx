import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import type { CookSettings, CookSettingsInput, DeliveryTerms, Language } from '../../api/types.ts'
import { date, tashkentToday } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { cardDigits, cardProblem } from '../../ui/card.ts'
import { DayChips } from '../../ui/DayChips.tsx'
import { textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { CardField } from '../../ui/PaymentCard.tsx'
import { SaveBar, Check, ErrorText, Field, FieldProblem, LoadError, Loading, PhotoPicker, Screen, Section, Select, TextArea, TimeRange } from '../../ui/ui.tsx'
import { List, RowButton } from '../../ui/list.tsx'
import { keys, useDeliveryTerms, useSave, useSettings, useSite } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const days = [1, 2, 3, 4, 5, 6, 7] as const
const hhmm = (value: string | null) => (value ? value.slice(0, 5) : '')

/** "@name · Ishlayapti": the server's status in words; one this app does not know is left out. */
function botLine(bot: NonNullable<CookSettings['bot']>): string {
  const key = `botStatusLine_${bot.status}` as MessageKey
  return t(key) === key ? `@${bot.username}` : `@${bot.username} · ${t(key)}`
}

/** The way the cook delivers in one line ("Masofaga qarab · Olib ketish"). */
function deliverySummary(terms: DeliveryTerms): string {
  const mode = t(`deliveryMode_${terms.mode}`)
  return terms.pickup.enabled ? `${mode} · ${t('deliveryPickupSection')}` : mode
}

/** Step 19: "Yetkazish shartlari" moved to its own screen; this row shows the current way and opens it. */
function DeliveryRow() {
  const navigation = useNavigation()
  const terms = useDeliveryTerms()
  return (
    <List>
      <RowButton
        title={t('deliveryTermsTitle')}
        subtitle={terms.data ? (terms.data.configured ? deliverySummary(terms.data) : t('stepDeliveryTermsTodo')) : undefined}
        onClick={() => navigation.push({ name: 'delivery' })}
      />
    </List>
  )
}

/** "Saytim" (21-qadam): the address and whether it is on. A server without sites has no row. */
function SiteRow() {
  const navigation = useNavigation()
  const site = useSite().data
  if (!site?.hostSuffix) return null
  return (
    <List>
      <RowButton
        title={t('siteTitle')}
        subtitle={site.slug === null ? t('siteNone') : `${site.slug}${site.hostSuffix} · ${t(site.enabled ? 'siteOn' : 'siteOff')}`}
        onClick={() => navigation.push({ name: 'site' })}
      />
    </List>
  )
}

function SettingsForm({ settings }: { settings: CookSettings }) {
  const api = useApi()
  const client = useQueryClient()
  const [workDays, setWorkDays] = useState<number[]>(settings.workDays)
  const [deadline, setDeadline] = useState(hhmm(settings.defaultDeadline))
  const [from, setFrom] = useState(hhmm(settings.defaultDeliveryFrom))
  const [to, setTo] = useState(hhmm(settings.defaultDeliveryTo))
  const storedCard = cardDigits(settings.cardNumber ?? '')
  const [card, setCard] = useState(storedCard)
  const [holder, setHolder] = useState(settings.cardHolder ?? '')
  const [bank, setBank] = useState(settings.cardBank ?? '')
  const [language, setLanguage] = useState<Language>(settings.language)
  const [notifyEachOrder, setNotifyEachOrder] = useState(settings.notifyEachOrder)
  const [botName, setBotName] = useState(settings.displayName)
  // The API does not tell the bot's description: the field starts empty, which means "as it is".
  const [description, setDescription] = useState('')
  const [sent, setSent] = useState({ name: settings.displayName, description: '' })

  const input = (): CookSettingsInput => ({
    workDays: days.filter((day) => workDays.includes(day)),
    defaultDeadline: deadline || null,
    defaultDeliveryFrom: from || null,
    defaultDeliveryTo: to || null,
    cardNumber: card || null,
    cardHolder: holder.trim() || null,
    cardBank: bank.trim() || null,
    language,
    notifyEachOrder,
  })

  /**
   * What was changed here of the bot's profile, null for nothing. Not the whole of it each time: a name that is sent
   * renames the bot once more, which Telegram allows only now and then, and would undo a new name from another device.
   */
  const botProfile = (): Api.BotProfileRequest | null => {
    const name = [sent.name, settings.displayName].includes(botName.trim()) ? null : botName.trim()
    const text = description.trim() === sent.description ? null : description.trim() || null
    return name === null && text === null ? null : { name, description: text }
  }

  // The settings last: a new language draws the panel anew, this form too, and a refusal of the bot's texts would go
  // with it. The answer goes into the cache at once, not after the reload: a form opened again meanwhile must not show
  // (and then save back) the old values.
  const put = async () => {
    const profile = botProfile()
    if (profile !== null) {
      await api.patch('/api/cook/bot-profile', profile)
      // The answer is empty: the name that was sent is what the settings now read.
      client.setQueryData<CookSettings>(keys.settings, (known) => known && { ...known, displayName: profile.name ?? known.displayName })
      setSent({ name: profile.name ?? sent.name, description: profile.description ?? sent.description })
    }
    client.setQueryData(keys.settings, await api.put<CookSettings>('/api/cook/settings', input()))
  }
  const save = useSave(put, [keys.settings], undefined, { done: 'saved' })
  // The stored number (perhaps saved before the Luhn check) is not judged again, like on the server.
  const problem = card === storedCard ? null : cardProblem(card)
  const check = useFormCheck({
    workDays: workDays.length === 0 ? t('workDaysRequired') : null,
    delivery: from && to && from > to ? t('deliveryOrder') : null,
    card: problem ? t(problem) : null,
    botName: textProblem(botName),
  }, save.error)
  const refusedSetting = fieldRefusal(save.error, { name: t('fieldLength', { max: '64' }), description: t('fieldTooLong', { max: '512' }) })
  const submit = check.checked(() => save.mutate(undefined))
  const photo = useSave(
    (file: File) => api.upload<CookSettings>('/api/cook/photo', file),
    [],
    (saved) => client.setQueryData(keys.settings, saved),
  )
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const subscription = `sub_${settings.subscription.status}` as MessageKey

  return (
    <>
      <Section>
        <PhotoPicker label={t('photo')} url={settings.photoUrl} alt={settings.displayName} onFile={(file) => photo.mutate(file)} busy={photo.isPending} />
        <ErrorText error={photo.error} />
      </Section>
      <form
        ref={check.form}
        noValidate
        onSubmit={(event) => {
          event.preventDefault()
          submit()
        }}
      >
        <Section title={t('workDays')}>
          <DayChips label={t('workDays')} days={days} name={(day) => t(`day${day as (typeof days)[number]}`)} value={workDays} onChange={setWorkDays} />
          <FieldProblem text={check.problem('workDays') ?? refusedSetting('workDays')} />
          <Field label={t('defaultDeadline')} type="time" value={deadline} onChange={(event) => setDeadline(event.target.value)} />
          <TimeRange
            legend={t('defaultDeliveryTime')}
            from={from}
            to={to}
            onFrom={setFrom}
            onTo={setTo}
            fromName={t('defaultDeliveryFrom')}
            toName={t('defaultDeliveryTo')}
          />
          <FieldProblem text={check.problem('delivery') ?? refusedSetting('defaultDeliveryFrom')} />
        </Section>
        <DeliveryRow />
        <SiteRow />
        <Section title={t('payment')}>
          <p className="mb-3 text-sm text-tg-hint">{t('cardPaymentHint')}</p>
          <CardField
            label={t('cardNumber')}
            value={card}
            onChange={setCard}
            // A typo shows once all 16 digits are in; a short number only when saving.
            error={problem === 'cardLuhn' ? t(problem) : (check.problem('card') ?? refusedSetting('cardNumber'))}
          />
          <Field label={t('cardHolder')} maxLength={100} autoComplete="off" value={holder} onChange={(event) => setHolder(event.target.value)} error={refusedSetting('cardHolder')} />
          <Field label={t('cardBank')} maxLength={32} autoComplete="off" hint={t('cardBankHint')} value={bank} onChange={(event) => setBank(event.target.value)} error={refusedSetting('cardBank')} />
          {/* An ownerless cook (cook handover): the language is its future owner's choice, the API keeps Uzbek. */}
          {settings.hasOwner !== false && (
            <Select
              label={t('language')}
              value={language}
              onChange={(event) => setLanguage(event.target.value as Language)}
              options={[
                { value: 'uz', label: t('lang_uz') },
                { value: 'ru', label: t('lang_ru') },
                { value: 'en', label: t('lang_en') },
              ]}
            />
          )}
        </Section>
        <Section title={t('notifications')}>
          <Check label={t('notifyEachOrder')} checked={notifyEachOrder} onChange={setNotifyEachOrder} />
          <small className="text-[13px] text-tg-hint">{t('notifyEachOrderHint')}</small>
        </Section>
        <Section title={t('botTitle')}>
          <p className="mb-2 text-sm">{settings.bot ? botLine(settings.bot) : t('botNone')}</p>
          <Field label={t('botName')} value={botName} maxLength={64} onChange={(event) => setBotName(event.target.value)} error={check.problem('botName') ?? refusedSetting('name')} />
          <TextArea
            label={t('botDescription')}
            value={description}
            onChange={setDescription}
            placeholder={t('botDescriptionKept')}
            error={refusedSetting('description') ?? refusedSetting('shortDescription')}
          />
        </Section>
        <ErrorText error={save.error} />
        {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
      </form>
      <Section title={t('subscription')}>
        <p>{t(subscription)}</p>
        {settings.subscription.trialEndsAt && settings.subscription.status === 'trial' && (
          <p className="mb-2 text-sm">{t('trialEnds', { date: date(tashkentToday(new Date(settings.subscription.trialEndsAt))) })}</p>
        )}
        {settings.subscription.planName && <p>{settings.subscription.planName}</p>}
      </Section>
    </>
  )
}

/** Sozlamalar (SPEC "Oshpaz paneli" 10). */
export function SettingsScreen() {
  const settings = useSettings()
  // The two rows are part of the form: arriving later, they would push the fields below them away from under a finger.
  const terms = useDeliveryTerms()
  const site = useSite()
  // `isFetched`, not `isPending`: a row's own mount asks a failed question again, which must not take the form away.
  const waiting = settings.isPending || !terms.isFetched || !site.isFetched
  return (
    <Screen title={t('settingsTitle')}>
      {waiting && <Loading />}
      <LoadError query={settings} />
      {!waiting && settings.data && <SettingsForm settings={settings.data} />}
    </Screen>
  )
}
