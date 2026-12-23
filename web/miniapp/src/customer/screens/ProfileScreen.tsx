import { useMutation, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { refusedWith } from '../../api/client.ts'
import type * as Api from '../../api/contract.generated.ts'
import type { CustomerAddress, CustomerMe, CustomerProfilePatch } from '../../api/customerTypes.ts'
import type { Language } from '../../api/types.ts'
import { lastError, useSave } from '../../api/useSave.ts'
import { languages, t } from '../../i18n/index.ts'
import { addressDetails, addressTitle } from '../../ui/address.ts'
import { StatusPill } from '../../ui/display.tsx'
import { useSwapFocus } from '../../ui/focus.ts'
import { isGone } from '../../ui/helpers.ts'
import { textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { StillOpen } from '../../ui/StillOpen.tsx'
import { Button, Check, Confirm, Field, Loading, Question, Screen, Section, Select } from '../../ui/ui.tsx'
import { customerKeys, useCustomerAddresses, useMe } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import type { CustomerRoute } from '../routes.ts'
import { CustomerError, LoadError, PrivacyPolicy } from '../ui.tsx'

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
    (address: CustomerAddress) => api.patch<CustomerMe>('/api/customer/profile', { addressId: address.id, group: launch.groupRef } satisfies Api.CustomerProfilePatch),
    [customerKeys.me, customerKeys.menus, customerKeys.allAddresses],
    (me) => client.setQueryData(customerKeys.me, me),
    { staleOn: ['address_not_found'], isDone: ({ id }) => addresses.data?.some((address) => address.id === id && address.isDefault) === true },
  )
  const deactivate = useSave(
    async (address: CustomerAddress) => {
      try {
        await api.post(`/api/customer/addresses/${address.id}/deactivate`)
      } catch (error) {
        // Taken off on another device already: what was asked is done.
        if (!isGone(error)) throw error
      }
    },
    [customerKeys.me, customerKeys.menus, customerKeys.allAddresses],
    undefined,
    { isDone: ({ id }) => addresses.data?.every((address) => address.id !== id) === true },
  )

  if (readOnly) return null
  return (
    <Section title={t('custAddressesTitle')} labelled>
      {addresses.isPending && <Loading />}
      <LoadError query={addresses} />
      <CustomerError error={lastError(makeDefault, deactivate)} />
      <ul aria-label={t('custAddressesTitle')} className="divide-y divide-tg-line">
        {addresses.data?.map((address) => (
          <li key={address.id} className="grid gap-1 py-3">
            <span className="flex flex-wrap items-center gap-2">
              <b className="min-w-0">{addressTitle(address.name, address.floor)}</b>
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

/**
 * "Ma'lumotlarimni o'chirish" is for every cook at once, so the question names them. The server is asked at each press:
 * while something is open with a cook, that stands under the button instead of the question.
 */
function ForgetMe() {
  const { api, onForgotten } = useCustomerSession()
  const asked = useMutation({ mutationFn: () => api.get<Api.ForgetState>('/api/customer/forget') })
  const forget = useSave(() => api.post('/api/customer/forget'), [], onForgotten)
  // Something opened after the question was asked: the refusal brings the same list.
  const refusal = refusedWith(forget.error, 'forget_blocked') ? (forget.error.body as Api.ForgetState) : null
  const state = refusal ?? asked.data
  const asking = state?.blockers.length === 0
  const { opener, inside } = useSwapFocus<HTMLButtonElement>(asking)
  const close = () => {
    // "Yo'q" after "Ha" is too late: the request is on its way.
    if (forget.isPending) return
    asked.reset()
    forget.reset()
  }

  return (
    <>
      {asking ? (
        <Question
          label={t('forgetMe')}
          hint={`${state.cooks.length ? t('forgetMeCooks', { cooks: state.cooks.join(', ') }) : `${t('forgetMe')}?`} ${t('forgetMeHint')}`}
          confirmLabel={t('custDeactivateConfirm')}
          onConfirm={() => forget.mutate(undefined)}
          onCancel={close}
          busy={forget.isPending}
          danger
          safe={inside}
        />
      ) : (
        <Button
          ref={opener}
          variant="danger-link"
          onClick={() => {
            close()
            asked.mutate()
          }}
          busy={asked.isPending}
        >
          {t('forgetMe')}
        </Button>
      )}
      {state && !asking && <StillOpen blockers={state.blockers} />}
      <CustomerError error={asked.error ?? (refusal ? null : forget.error)} />
    </>
  )
}

type Typed = Extract<CustomerRoute, { name: 'profile' }>['typed']

function ProfileForm({ me, typed }: { me: CustomerMe; typed: Typed }) {
  const { api, preview, changeLanguage } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  // A name saved since then is newer than what was typed.
  const [name, setName] = useState(typed?.over === me.user.firstName ? typed.name : me.user.firstName)
  const save = useSave(
    (patch: CustomerProfilePatch) => api.patch<CustomerMe>('/api/customer/profile', patch),
    [],
    (next, patch) => {
      client.setQueryData(customerKeys.me, next)
      if (patch.language) changeLanguage(patch.language)
    },
    { done: 'saved' },
  )
  const profile = me.profile
  const readOnly = preview || profile === null
  const check = useFormCheck({ name: textProblem(name) }, save.error)
  const refused = fieldRefusal(save.error, { firstName: t('fieldLength', { max: '64' }) })
  const saveName = check.checked(() => save.mutate({ firstName: name.trim() }))

  return (
    <>
      <Section>
        <form
          ref={check.form}
          noValidate
          onSubmit={(event) => {
            event.preventDefault()
            saveName()
          }}
        >
          <Field
            label={t('firstName')}
            value={name}
            onChange={(event) => setName(event.target.value)}
            required
            maxLength={64}
            disabled={readOnly}
            autoComplete="given-name"
            error={check.problem('name') ?? refused('firstName')}
          />
          {!readOnly && name.trim() !== me.user.firstName && (
            <Button type="submit" busy={save.isPending}>
              {t('save')}
            </Button>
          )}
        </form>
        <p>
          {t('phone')}: {me.user.phone ?? t('custPhoneNotVerified')}
        </p>
      </Section>
      <Addresses readOnly={readOnly} />
      <Section>
        <Select
          label={t('language')}
          value={me.user.language}
          disabled={readOnly}
          onChange={(event) => {
            // The other language draws every screen anew: a name typed here goes with it.
            navigation.replace({ name: 'profile', typed: { name, over: me.user.firstName } })
            save.mutate({ language: event.target.value as Language })
          }}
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
      <CustomerError error={save.error} />
      <PrivacyPolicy />
      {!preview && <ForgetMe />}
    </>
  )
}

/**
 * "Profil" (SPEC "Mijoz Mini App'i" 6): name, phone, address, language, deadline reminder, and at the end erasing their data.
 */
export function ProfileScreen({ typed }: { typed?: Typed }) {
  const me = useMe()
  return (
    <Screen title={t('custProfileTitle')}>
      {me.isPending && <Loading />}
      <LoadError query={me} />
      {me.data && <ProfileForm me={me.data} typed={typed} />}
    </Screen>
  )
}
