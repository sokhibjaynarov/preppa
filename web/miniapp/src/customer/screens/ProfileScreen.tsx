import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type { CustomerMe, CustomerProfilePatch } from '../../api/customerTypes.ts'
import type { Language } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { t } from '../../i18n/index.ts'
import { Button, Check, Field, Loading, Screen, Section, Select, Status } from '../../ui/ui.tsx'
import { AddressPicker } from '../AddressPicker.tsx'
import { customerKeys, useMe } from '../queries.ts'
import { useCustomerSession } from '../routes.ts'
import { addressTitle } from '../text.ts'
import { CustomerError } from '../ui.tsx'

const languages: Language[] = ['uz', 'ru']

function ProfileForm({ me }: { me: CustomerMe }) {
  const { api, preview, changeLanguage } = useCustomerSession()
  const client = useQueryClient()
  const [name, setName] = useState(me.user.firstName)
  const [saved, setSaved] = useState(false)
  const [changingAddress, setChangingAddress] = useState(false)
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
  const address = profile?.address ?? null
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
      <Section title={t('addressLabel')}>
        <p>{address ? addressTitle(address.name, address.floor) : <span className="text-tg-hint">{t('custNoAddressYet')}</span>}</p>
        {!readOnly && !changingAddress && (
          <Button variant="link" onClick={() => setChangingAddress(true)}>
            {t('custChangeAddress')}
          </Button>
        )}
        {changingAddress && <AddressPicker current={address} autoSelectSingle={false} onChosen={() => setChangingAddress(false)} />}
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

/** "Profil" (SPEC "Mijoz Mini App'i" 6): name, phone, address, language, deadline reminder. */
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
