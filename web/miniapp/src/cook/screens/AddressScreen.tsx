import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import type { Address, AddressInput } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, ErrorText, Field, Loading, Screen, Section } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const text = (value: string) => value.trim() || null

function AddressForm({ address }: { address?: Address }) {
  const api = useApi()
  const navigation = useNavigation()
  const [values, setValues] = useState({
    name: address?.name ?? '',
    addressText: address?.addressText ?? '',
    lat: address?.lat?.toString() ?? '',
    lng: address?.lng?.toString() ?? '',
    entrance: address?.entrance ?? '',
    floor: address?.floor ?? '',
    apartment: address?.apartment ?? '',
    landmark: address?.landmark ?? '',
    note: address?.note ?? '',
    contactName: address?.contactName ?? '',
    contactPhone: address?.contactPhone ?? '',
    deliveryFee: address ? String(address.deliveryFee) : '',
  })
  const set = (field: keyof typeof values) => (event: { target: { value: string } }) => setValues({ ...values, [field]: event.target.value })

  const input = (): AddressInput => ({
    name: values.name.trim(),
    addressText: text(values.addressText),
    lat: values.lat ? Number(values.lat) : null,
    lng: values.lng ? Number(values.lng) : null,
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
    () => navigation.back(),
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
        <div className="grid grid-cols-2 gap-2">
          <Field label={t('lat')} inputMode="decimal" value={values.lat} onChange={set('lat')} />
          <Field label={t('lng')} inputMode="decimal" value={values.lng} onChange={set('lng')} />
        </div>
        <div className="grid grid-cols-3 gap-2">
          <Field label={t('entrance')} value={values.entrance} onChange={set('entrance')} />
          <Field label={t('floor')} value={values.floor} onChange={set('floor')} />
          <Field label={t('apartment')} value={values.apartment} onChange={set('apartment')} />
        </div>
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
