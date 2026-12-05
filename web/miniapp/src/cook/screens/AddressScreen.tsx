import { useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import type { Address, AddressInput } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { LocationFallback } from '../../map/LocationFallback.tsx'
import { MapPicker } from '../../map/MapPicker.tsx'
import { useMainButton } from '../../telegram/sdk.ts'
import { clearDraft, peekDraft, saveDraft } from '../../ui/formDraft.ts'
import { Button, ErrorText, Field, FieldRow, Loading, Screen, Section } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { useImpersonation } from '../impersonation.ts'
import { keys, useSave, useSettings } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const text = (value: string) => value.trim() || null

/** Asked for only when the map failed: the cook's bot, whose chat gets the location button. */
function CookLocationFallback({ onPoint, beforeOpen }: { onPoint: (point: { lat: number; lng: number }) => void; beforeOpen: () => void }) {
  const api = useApi()
  const settings = useSettings()
  if (settings.isPending) return <Loading />
  return <LocationFallback api={api} path="/api/cook/location-request" botUsername={settings.data?.bot?.username ?? null} canMessage onPoint={onPoint} beforeOpen={beforeOpen} />
}

function AddressForm({ address }: { address?: Address }) {
  const api = useApi()
  const navigation = useNavigation()
  // The bot fallback messages the cook's own chat, not the admin acting as the cook (403 impersonation_not_allowed).
  const impersonating = useImpersonation() !== null
  // Typing saved before the bot's chat opened (the map fallback) comes back, once.
  const [draft] = useState(() => peekDraft('cook', address?.id ?? null))
  useEffect(() => {
    if (draft) clearDraft('cook')
  }, [draft])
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
    deliveryFee: address ? String(address.deliveryFee) : '',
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
    deliveryFee: toNumber(values.deliveryFee) ?? 0,
  })

  const save = useSave(
    () => (address ? api.put<Address>(`/api/cook/addresses/${address.id}`, input()) : api.post<Address>('/api/cook/addresses', input())),
    [['addresses'], keys.start],
    () => {
      clearDraft('cook')
      navigation.back()
    },
  )
  const archive = useSave(
    () => api.post<Address>(`/api/cook/addresses/${address!.id}/${address!.active ? 'archive' : 'restore'}`),
    [['addresses'], ['address', address?.id]],
    () => navigation.back(),
  )
  const native = useMainButton({ text: t('save'), onClick: () => save.mutate(undefined), loading: save.isPending })

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        save.mutate(undefined)
      }}
    >
      <Section>
        <Field label={t('name')} value={values.name} onChange={set('name')} required maxLength={100} />
        <Field label={t('addressText')} value={values.addressText} onChange={set('addressText')} />
        <MapPicker
          api={api}
          value={point}
          onChange={setPoint}
          fallback={
            impersonating ? (
              <p className="text-sm text-tg-hint">{t('code_impersonation_not_allowed')}</p>
            ) : (
              // Plan decision 7: an old phone without a map still saves a shared address, through the cook's own bot.
              <CookLocationFallback onPoint={setPoint} beforeOpen={() => saveDraft('cook', address?.id ?? null, values)} />
            )
          }
        />
        <FieldRow columns={3}>
          <Field label={t('entrance')} value={values.entrance} onChange={set('entrance')} />
          <Field label={t('floor')} value={values.floor} onChange={set('floor')} />
          <Field label={t('apartment')} value={values.apartment} onChange={set('apartment')} />
        </FieldRow>
        <Field label={t('landmark')} value={values.landmark} onChange={set('landmark')} />
        <Field label={t('addressNote')} value={values.note} onChange={set('note')} />
        <Field label={t('contactName')} value={values.contactName} onChange={set('contactName')} />
        <Field label={t('contactPhone')} type="tel" inputMode="tel" value={values.contactPhone} onChange={set('contactPhone')} />
        <Field label={t('deliveryFee')} inputMode="numeric" value={values.deliveryFee} onChange={set('deliveryFee')} required />
      </Section>
      <ErrorText error={save.error} />
      {!native && (
        <Button variant="primary" type="submit" busy={save.isPending}>
          {t('save')}
        </Button>
      )}
      {address && (
        <Section>
          <Button variant={address.active ? 'danger' : 'secondary'} onClick={() => archive.mutate(undefined)} busy={archive.isPending}>
            {address.active ? t('archive') : t('restore')}
          </Button>
          <ErrorText error={archive.error} />
        </Section>
      )}
    </form>
  )
}

/** One shared address: name, map point, text, entrance, floor, apartment, landmark, note, contact, delivery fee. */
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
      <ErrorText error={address.error} />
      {(id === undefined || address.data) && <AddressForm key={address.data?.id ?? 'new'} address={address.data} />}
    </Screen>
  )
}
