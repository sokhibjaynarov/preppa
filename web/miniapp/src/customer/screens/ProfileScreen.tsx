import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type { CustomerAddress, CustomerMe, CustomerProfilePatch } from '../../api/customerTypes.ts'
import type { Language } from '../../api/types.ts'
import { useSave } from '../../api/useSave.ts'
import { t } from '../../i18n/index.ts'
import { addressDetails, addressTitle } from '../../ui/address.ts'
import { StatusPill } from '../../ui/display.tsx'
import { Button, Check, Confirm, Field, Loading, Screen, Section, Select, Status } from '../../ui/ui.tsx'
import { customerKeys, useCustomerAddresses, useMe } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { CustomerError } from '../ui.tsx'

const languages: Language[] = ['uz', 'ru']

/**
 * "Manzillarim": the customer's own addresses (add, edit, deactivate) and the shared ones they may use (their default
 * and the group's they came from); any of them can be the default, pre-selected in the cart.
 */
function Addresses({ readOnly }: { readOnly: boolean }) {
  const { api, launch } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const addresses = useCustomerAddresses(launch.groupRef, !readOnly)
  const makeDefault = useSave(
    (address: CustomerAddress) => api.patch<CustomerMe>('/api/customer/profile', { addressId: address.id, group: launch.groupRef }),
    [customerKeys.menus, ['customer', 'addresses']],
    (me) => client.setQueryData(customerKeys.me, me),
  )
  const deactivate = useSave(
    (address: CustomerAddress) => api.post(`/api/customer/addresses/${address.id}/deactivate`),
    [customerKeys.me, customerKeys.menus, ['customer', 'addresses']],
  )

  if (readOnly) return null
  return (
    <Section title={t('custAddressesTitle')} labelled>
      {addresses.isPending && <Loading />}
      <CustomerError error={addresses.error ?? makeDefault.error ?? deactivate.error} onRetry={addresses.error ? () => void addresses.refetch() : undefined} />
      <ul aria-label={t('custAddressesTitle')} className="divide-y divide-tg-line">
        {addresses.data?.map((address) => (
          <li key={address.id} className="grid gap-1 py-3">
            <span className="flex flex-wrap items-center gap-2">
              <b className="min-w-0 break-words">{addressTitle(address.name, address.floor)}</b>
              {address.isDefault && <StatusPill tone="success">{t('custDefaultBadge')}</StatusPill>}
            </span>
            {addressDetails({ ...address, floor: null }) && <span className="text-sm text-tg-hint">{addressDetails({ ...address, floor: null })}</span>}
            <span className="flex flex-wrap items-center gap-x-3 gap-y-1">
              {!address.isDefault && (
                <Button variant="link" label={t('custMakeDefault', { name: address.name })} onClick={() => makeDefault.mutate(address)} busy={makeDefault.isPending}>
                  {t('custMakeDefaultText')}
                </Button>
              )}
              {address.kind === 'personal' && (
                <Button variant="link" label={t('custEditAddress', { name: address.name })} onClick={() => navigation.push({ name: 'address-form', id: address.id })}>
                  {t('custEditAddressText')}
                </Button>
              )}
              {address.kind === 'personal' && (
                <span className="ml-auto has-[[role=group]]:ml-0 has-[[role=group]]:w-full">
                  <DeactivateAddress address={address} onConfirm={() => deactivate.mutate(address)} busy={deactivate.isPending} />
                </span>
              )}
            </span>
          </li>
        ))}
      </ul>
      <Button onClick={() => navigation.push({ name: 'address-form' })}>{t('custNewAddress')}</Button>
    </Section>
  )
}

function DeactivateAddress({ address, onConfirm, busy }: { address: CustomerAddress; onConfirm: () => void; busy: boolean }) {
  return (
    <Confirm label={t('custDeactivateAddress', { name: address.name })} compactLabel={t('custDeactivateAddressText')} confirmLabel={t('custDeactivateConfirm')} onConfirm={onConfirm} busy={busy} />
  )
}

function ProfileForm({ me }: { me: CustomerMe }) {
  const { api, preview, changeLanguage } = useCustomerSession()
  const client = useQueryClient()
  const [name, setName] = useState(me.user.firstName)
  const [saved, setSaved] = useState(false)
  const save = useSave(
    (patch: CustomerProfilePatch) => api.patch<CustomerMe>('/api/customer/profile', patch),
    [],
    (next, patch) => {
      client.setQueryData(customerKeys.me, next)
      if (patch.language) changeLanguage(patch.language)
      setSaved(true)
    },
    { done: 'saved' },
  )
  const profile = me.profile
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
      <Addresses readOnly={readOnly} />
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
        {me.cook.debtRemindersEnabled && (
          <>
            <Check
              label={t('custDebtReminders')}
              checked={profile?.debtRemindersEnabled ?? true}
              disabled={readOnly || save.isPending}
              onChange={(debtRemindersEnabled) => save.mutate({ debtRemindersEnabled })}
            />
            <p className="mb-2 text-sm text-tg-hint">{t('custDebtRemindersHint')}</p>
          </>
        )}
      </Section>
      <Status text={saved && !save.isPending ? t('saved') : null} />
      <CustomerError error={save.error} />
    </>
  )
}

/**
 * "Profil" (SPEC "Mijoz Mini App'i" 6): name, phone, address, language, deadline reminder, and the weekly debt reminder
 * when the cook sends it (step 15; the reminder text tells the customer to turn it off here).
 */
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
