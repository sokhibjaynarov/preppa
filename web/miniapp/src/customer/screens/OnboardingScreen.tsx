import { useQueryClient } from '@tanstack/react-query'
import { useCallback, useEffect, useRef, useState } from 'react'
import type { CustomerMe } from '../../api/customerTypes.ts'
import { useSave } from '../../api/useSave.ts'
import { readFirstName } from '../../auth/launchParams.ts'
import { t } from '../../i18n/index.ts'
import { askPhoneAccess, askWriteAccess } from '../../telegram/sdk.ts'
import { focusHeading } from '../../ui/focus.ts'
import { Button, Loading, Screen, Section, Status } from '../../ui/ui.tsx'
import { AddressForm } from '../AddressForm.tsx'
import { AddressPicker } from '../AddressPicker.tsx'
import { customerKeys, timing, useMe } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { readSession, writeSession } from '../storage.ts'
import { CustomerError, LoadError, PrivacyPolicy } from '../ui.tsx'

type PhoneState = 'idle' | 'waiting' | 'timeout' | 'cancelled' | 'unavailable'

/**
 * The phone is verified by the bot, not by the Mini App: the app opens a pending request, asks Telegram to share
 * the contact with the bot, and waits until the bot webhook has verified it (SPEC "Mijoz profillari").
 */
function PhoneStep({ me, onPoll }: { me: CustomerMe; onPoll: (polling: boolean) => void }) {
  const { api } = useCustomerSession()
  const [state, setState] = useState<PhoneState>('idle')
  const start = useSave(
    async () => {
      await api.post('/api/customer/phone')
      return askPhoneAccess()
    },
    [],
    (result) => {
      if (result === 'sent') setState('waiting')
      else setState(result)
    },
  )

  useEffect(() => {
    if (state !== 'waiting') return
    onPoll(true)
    const timer = window.setTimeout(() => setState('timeout'), timing.phoneTimeoutMs)
    // Also on unmount: the step goes away once the phone is verified.
    return () => {
      window.clearTimeout(timer)
      onPoll(false)
    }
  }, [state, onPoll])

  const name = me.user.firstName || readFirstName() || ''
  return (
    <Section title={t('custPhoneTitle')}>
      <p>{t('custHello', { name })}</p>
      <p className="mb-2 text-sm text-tg-hint">{t('custPhoneHint')}</p>
      {state === 'waiting' ? (
        <p role="status">{t('custPhoneWaiting')}</p>
      ) : (
        <>
          <Status
            text={
              state === 'timeout'
                ? t('custPhoneTimeout')
                : state === 'cancelled'
                  ? t('custPhoneCancelled')
                  : state === 'unavailable'
                    ? t('custPhoneUnavailable')
                    : null
            }
          />
          <CustomerError error={start.error} />
          <Button variant="primary" onClick={() => start.mutate(undefined)} busy={start.isPending}>
            {state === 'idle' ? t('custPhoneButton') : t('custPhoneRetry')}
          </Button>
        </>
      )}
      <PrivacyPolicy />
    </Section>
  )
}

/** Waiting for `/me` to show the next step; when it failed, the error with a retry instead of a loader for ever. */
function Waiting() {
  const me = useMe()
  return me.error ? <CustomerError error={me.error} onRetry={() => void me.refetch()} /> : <Loading />
}

/** Creates the customer's profile at this cook, once the phone is verified (never before: SPEC "Mijoz profillari"). */
function ProfileStep() {
  const { api } = useCustomerSession()
  const create = useSave(() => api.post('/api/customer/profile'), [customerKeys.me])
  const started = useRef(false)
  useEffect(() => {
    if (started.current) return
    started.current = true
    create.mutate(undefined)
  }, [create])

  if (create.error) return <CustomerError error={create.error} onRetry={() => create.mutate(undefined)} />
  return create.isSuccess ? <Waiting /> : <Loading />
}

/** `requestWriteAccess`, so the bot can tell the customer about their order; asked once per session, may be skipped. */
function WriteAccessStep({ onDone }: { onDone: () => void }) {
  const { api } = useCustomerSession()
  const asked = useRef(false)
  useEffect(() => {
    if (asked.current) return
    asked.current = true
    void (async () => {
      if ((await askWriteAccess()) === 'allowed') {
        try {
          await api.post('/api/customer/write-access')
        } catch {
          // Not essential: the bot also learns it from Telegram's write_access_allowed message.
        }
      }
      onDone()
    })()
  }, [api, onDone])

  return <Loading />
}

/**
 * The first address: a single shared address of the group the customer came from is picked without asking; several
 * are offered; with none (no group, or a group without addresses) the customer puts their own on the map.
 */
function AddressStep({ onDone, onPickup }: { onDone: () => void; onPickup: (() => void) | null }) {
  const [adding, setAdding] = useState(false)
  const add = useCallback(() => setAdding(true), [])
  // Step 19: with pickup on, the address may wait; the order goes to the pickup place.
  const pickup = onPickup && (
    <Section>
      <p className="mb-2 text-sm">{t('custPickupOnlyHint')}</p>
      <Button onClick={onPickup}>{t('custPickupOnlyButton')}</Button>
    </Section>
  )
  if (adding) {
    return (
      <>
        {pickup}
        <h2 ref={focusHeading} className="mb-2 text-lg font-extrabold">
          {t('custNewAddressTitle')}
        </h2>
        <AddressForm onSaved={onDone} />
      </>
    )
  }
  return (
    <>
      {pickup}
      <AddressPicker current={null} autoSelectSingle onChosen={onDone} onAddNew={add} onEmpty={add} />
    </>
  )
}

/**
 * "Birinchi kirish" (SPEC "Mijoz Mini App'i" 2), once per cook: phone (shared with the bot), the profile, the address
 * (from the group the customer came from), then permission for the bot to write. Ends at the cart.
 */
export function OnboardingScreen({ menuId }: { menuId: number }) {
  const { preview, carts } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const client = useQueryClient()
  const [polling, setPolling] = useState(false)
  const me = useMe(polling ? timing.phonePollMs : false)
  const writeKey = 'preppa.writeAccessAsked'
  const [writeAsked, setWriteAsked] = useState(() => readSession(writeKey) === '1')
  const [addressDone, setAddressDone] = useState(false)
  const [pickupOnly, setPickupOnly] = useState(false)

  const data = me.data
  const address = data?.profile?.address ?? null
  const finishAddress = useCallback(() => setAddressDone(true), [])
  const finishWrite = useCallback(() => {
    writeSession(writeKey, '1')
    setWriteAsked(true)
  }, [])
  const pickupOffered = data?.cook.delivery?.pickup != null
  const choosePickup = useCallback(() => {
    carts.set(menuId, { ...carts.get(menuId), pickup: true })
    setPickupOnly(true)
  }, [carts, menuId])
  const ready = data?.profile && (address || pickupOnly) && (writeAsked || data.profile.canMessage)

  useEffect(() => {
    if (ready) {
      void client.invalidateQueries({ queryKey: customerKeys.menus })
      navigation.replace({ name: 'cart', menuId })
    }
  }, [ready, navigation, menuId, client])

  let step
  if (preview) step = <Status text={t('code_cook_preview')} />
  else if (!data) step = me.error ? <LoadError query={me} /> : <Loading />
  else if (!data.phoneVerified) step = <PhoneStep me={data} onPoll={setPolling} />
  else if (!data.profile) step = <ProfileStep />
  else if (!address && !addressDone && !pickupOnly) step = <AddressStep onDone={finishAddress} onPickup={pickupOffered ? choosePickup : null} />
  else if (!address && !pickupOnly) step = <Waiting />
  else if (!writeAsked && !data.profile.canMessage) step = <WriteAccessStep onDone={finishWrite} />
  else step = <Waiting />

  // The phone and the address are two screens to the customer: with the key, the second one takes the focus as well.
  return (
    <Screen key={data?.phoneVerified ? 'address' : 'phone'} title={t('custOnboardingTitle')}>
      {step}
    </Screen>
  )
}
