import { useQuery, useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import type { Address, AddressInput } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { LocationFallback } from '../../map/LocationFallback.tsx'
import { MapPicker } from '../../map/MapPicker.tsx'
import { useMainButton } from '../../telegram/sdk.ts'
import { textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { clearDraft, peekDraft, saveDraft, useDraftUntilLeft } from '../../ui/formDraft.ts'
import { SaveBar, Button, ErrorText, Field, FieldRow, LoadError, Loading, Screen, Section } from '../../ui/ui.tsx'
import { useImpersonation } from '../impersonation.ts'
import { keys, useSave, useSettings } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const text = (value: string) => value.trim() || null

/** Asked for only when the map failed: the cook's bot, whose chat gets the location button. */
export function CookLocationFallback({ onPoint, beforeOpen }: { onPoint: (point: { lat: number; lng: number }) => void; beforeOpen: () => void }) {
  const api = useApi()
  const settings = useSettings()
  if (settings.isPending) return <Loading />
  return <LocationFallback api={api} path="/api/cook/location-request" botUsername={settings.data?.bot?.username ?? null} canMessage onPoint={onPoint} beforeOpen={beforeOpen} />
}

function AddressForm({ address }: { address?: Address }) {
  const api = useApi()
  const navigation = useNavigation()
  const client = useQueryClient()
  // The bot fallback messages the cook's own chat, not the admin acting as the cook (403 impersonation_not_allowed).
  const impersonating = useImpersonation() !== null
  // Made once per form: "Saqlash" pressed again after a lost answer changes the address it made, not a second one.
  const [requestId] = useState(() => globalThis.crypto.randomUUID())
  // Typing saved before the bot's chat opened (the map fallback) comes back, once.
  const [draft] = useState(() => peekDraft('cook', address?.id ?? null))
  useDraftUntilLeft('cook', draft)
  const [values, setValues] = useState({
    name: address?.name ?? '',
    addressText: address?.addressText ?? '',
    entrance: address?.entrance ?? '',
    floor: address?.floor ?? '',
    apartment: address?.apartment ?? '',
    landmark: address?.landmark ?? '',
    note: address?.note ?? '',
    contactName: address?.contactName ?? '',
    contactPhone: address?.contactPhone ?? '',
    ...draft?.values,
  })
  const [point, setPoint] = useState(address?.lat != null && address.lng != null ? { lat: address.lat, lng: address.lng } : null)
  const set = (field: keyof typeof values) => (event: { target: { value: string } }) => setValues({ ...values, [field]: event.target.value })

  const input = (): AddressInput => ({
    name: values.name.trim(),
    addressText: text(values.addressText),
    lat: point?.lat ?? null,
    lng: point?.lng ?? null,
    entrance: text(values.entrance),
    floor: text(values.floor),
    apartment: text(values.apartment),
    landmark: text(values.landmark),
    note: text(values.note),
    contactName: text(values.contactName),
    contactPhone: text(values.contactPhone),
  })

  const save = useSave(
    () =>
      address
        ? api.put<Address>(`/api/cook/addresses/${address.id}`, input())
        : api.post<Address>('/api/cook/addresses', { clientRequestId: requestId, ...input() } satisfies Api.AddressRequest),
    [['addresses'], keys.start],
    (saved) => {
      // The form of this address reads it by its own key: opened again, it must show what was just saved.
      client.setQueryData(['address', saved.id], saved)
      clearDraft('cook')
      navigation.back()
    },
    { done: 'addressSaved' },
  )
  const archive = useSave(
    (active: boolean) => api.post<Address>(`/api/cook/addresses/${address!.id}/${active ? 'restore' : 'archive'}`),
    [['addresses'], keys.start],
    (saved) => {
      client.setQueryData(['address', saved.id], saved)
      navigation.back()
    },
    { isDone: (active) => address?.active === active },
  )
  const check = useFormCheck({ name: textProblem(values.name) }, save.error)
  const refused = fieldRefusal(save.error, { name: t('fieldLength', { max: '100' }) })
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })

  return (
    <form
      ref={check.form}
      noValidate
      onSubmit={(event) => {
        event.preventDefault()
        submit()
      }}
    >
      <Section>
        <Field label={t('name')} value={values.name} onChange={set('name')} required maxLength={100} error={check.problem('name') ?? refused('name')} />
        <Field label={t('addressText')} value={values.addressText} onChange={set('addressText')} error={refused('addressText')} />
        <MapPicker
          api={api}
          value={point}
          onChange={setPoint}
          fallback={
            impersonating ? (
              <p className="text-sm text-tg-hint">{t('code_impersonation_not_allowed')}</p>
            ) : (
              // Plan decision 7: an old phone without a map still saves a shared address, through the cook's own bot.
              <CookLocationFallback onPoint={setPoint} beforeOpen={() => {
                  // One form is left at a time: the app comes back to this one.
                  clearDraft('delivery')
                  saveDraft('cook', address?.id ?? null, values)
                }} />
            )
          }
        />
        <FieldRow columns={3}>
          <Field label={t('entrance')} value={values.entrance} onChange={set('entrance')} error={refused('entrance')} />
          <Field label={t('floor')} value={values.floor} onChange={set('floor')} error={refused('floor')} />
          <Field label={t('apartment')} value={values.apartment} onChange={set('apartment')} error={refused('apartment')} />
        </FieldRow>
        <Field label={t('landmark')} value={values.landmark} onChange={set('landmark')} error={refused('landmark')} />
        <Field label={t('addressNote')} value={values.note} onChange={set('note')} error={refused('note')} />
        <Field label={t('contactName')} value={values.contactName} onChange={set('contactName')} error={refused('contactName')} />
        <Field label={t('contactPhone')} type="tel" inputMode="tel" value={values.contactPhone} onChange={set('contactPhone')} error={refused('contactPhone')} />
      </Section>
      <ErrorText error={save.error} />
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
      {address && (
        <Section>
          <Button variant={address.active ? 'danger' : 'secondary'} onClick={() => archive.mutate(!address.active)} busy={archive.isPending}>
            {address.active ? t('archive') : t('restore')}
          </Button>
          <ErrorText error={archive.error} />
        </Section>
      )}
    </form>
  )
}

/** One shared address: name, map point, text, entrance, floor, apartment, landmark, note, contact (the fee comes from the delivery terms). */
export function AddressScreen({ id }: { id?: number }) {
  const api = useApi()
  const address = useQuery({
    queryKey: ['address', id],
    queryFn: ({ signal }) => api.get<Address>(`/api/cook/addresses/${id}`, signal),
    enabled: id !== undefined,
  })

  return (
    <Screen title={id === undefined ? t('addAddress') : (address.data?.name ?? t('addressesTitle'))}>
      {id !== undefined && address.isPending && <Loading />}
      <LoadError query={address} />
      {(id === undefined || address.data) && <AddressForm key={address.data?.id ?? 'new'} address={address.data} />}
    </Screen>
  )
}
