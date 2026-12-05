import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type { CustomerMe, CustomerProfilePatch } from '../../api/customerTypes.ts'
import type { Language } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { t } from '../../i18n/index.ts'
import { Button, Check, Field, Loading, Screen, Section, Select, Status } from '../../ui/ui.tsx'
import { OfficePicker } from '../OfficePicker.tsx'
import { customerKeys, useMe } from '../queries.ts'
import { useCustomerSession } from '../routes.ts'
import { officeLabel } from '../text.ts'
import { CustomerError } from '../ui.tsx'

const languages: Language[] = ['uz', 'ru']

function ProfileForm({ me }: { me: CustomerMe }) {
  const { api, preview, changeLanguage } = useCustomerSession()
  const client = useQueryClient()
  const [name, setName] = useState(me.user.firstName)
  const [saved, setSaved] = useState(false)
  const [changingOffice, setChangingOffice] = useState(false)
  const save = useSave(
    (patch: CustomerProfilePatch) => api.patch<CustomerMe>('/api/customer/profile', patch),
    [],
    (next, patch) => {
      client.setQueryData(customerKeys.me, next)
      if (patch.language) changeLanguage(patch.language)
      setSaved(true)
    },
  )
  const profile = me.profile
  const office = profile?.office ?? null
  const readOnly = preview || profile === null

  return (
    <>
      <Section>
        <form
          onSubmit={(event) => {
            event.preventDefault()
            if (name.trim()) save.mutate({ firstName: name.trim() })
          }}
        >
          <Field label={t('firstName')} value={name} onChange={(event) => setName(event.target.value)} disabled={readOnly} autoComplete="given-name" />
          {!readOnly && name.trim() !== me.user.firstName && (
            <Button type="submit" busy={save.isPending}>
              {t('save')}
            </Button>
          )}
        </form>
        <p>
          {t('phone')}: {me.user.phone ?? <span className="text-tg-hint">{t('custPhoneNotVerified')}</span>}
        </p>
      </Section>
      <Section title={t('office')}>
        <p>{office ? officeLabel(office.name, office.floorNote) : <span className="text-tg-hint">{t('custNoOfficeYet')}</span>}</p>
        {!readOnly && !changingOffice && (
          <Button variant="link" onClick={() => setChangingOffice(true)}>
            {t('custChangeOffice')}
          </Button>
        )}
        {changingOffice && <OfficePicker current={office} autoSelectSingle={false} onChosen={() => setChangingOffice(false)} />}
      </Section>
      <Section>
        <Select
          label={t('language')}
          value={me.user.language}
          disabled={readOnly}
          onChange={(event) => save.mutate({ language: event.target.value as Language })}
          options={languages.map((value) => ({ value, label: t(`lang_${value}`) }))}
        />
        <Check
          label={t('custReminders')}
          checked={profile?.remindersEnabled ?? false}
          disabled={readOnly || save.isPending}
          onChange={(remindersEnabled) => save.mutate({ remindersEnabled })}
        />
        <p className="mb-2 text-sm text-tg-hint">{t('custRemindersHint')}</p>
      </Section>
      <Status text={saved && !save.isPending ? t('saved') : null} />
      <CustomerError error={save.error} />
    </>
  )
}

/** "Profil" (SPEC "Mijoz Mini App'i" 6): name, phone, office, language, deadline reminder. */
export function ProfileScreen() {
  const me = useMe()
  return (
    <Screen title={t('custProfileTitle')}>
      {me.isPending && <Loading />}
      <CustomerError error={me.error} onRetry={() => void me.refetch()} />
      {me.data && <ProfileForm me={me.data} />}
    </Screen>
  )
}
