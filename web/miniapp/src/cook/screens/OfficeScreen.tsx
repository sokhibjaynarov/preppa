import { useQuery } from '@tanstack/react-query'
import { useState } from 'react'
import type { Office, OfficeInput } from '../../api/types.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, ErrorText, Field, Loading, Screen, Section } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const text = (value: string) => value.trim() || null

function OfficeForm({ office }: { office?: Office }) {
  const api = useApi()
  const navigation = useNavigation()
  const [values, setValues] = useState({
    name: office?.name ?? '',
    address: office?.address ?? '',
    lat: office?.lat?.toString() ?? '',
    lng: office?.lng?.toString() ?? '',
    floorNote: office?.floorNote ?? '',
    contactName: office?.contactName ?? '',
    contactPhone: office?.contactPhone ?? '',
    deliveryFee: office ? String(office.deliveryFee) : '',
  })
  const set = (field: keyof typeof values) => (event: { target: { value: string } }) => setValues({ ...values, [field]: event.target.value })

  const input = (): OfficeInput => ({
    name: values.name.trim(),
    address: text(values.address),
    lat: values.lat ? Number(values.lat) : null,
    lng: values.lng ? Number(values.lng) : null,
    floorNote: text(values.floorNote),
    contactName: text(values.contactName),
    contactPhone: text(values.contactPhone),
    deliveryFee: toNumber(values.deliveryFee) ?? 0,
  })

  const save = useSave(
    () => (office ? api.put<Office>(`/api/cook/offices/${office.id}`, input()) : api.post<Office>('/api/cook/offices', input())),
    [['offices'], keys.start],
    () => navigation.back(),
  )
  const archive = useSave(
    () => api.post<Office>(`/api/cook/offices/${office!.id}/${office!.active ? 'archive' : 'restore'}`),
    [['offices'], ['office', office?.id]],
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
        <Field label={t('address')} value={values.address} onChange={set('address')} />
        <div className="grid grid-cols-2 gap-2">
          <Field label={t('lat')} inputMode="decimal" value={values.lat} onChange={set('lat')} />
          <Field label={t('lng')} inputMode="decimal" value={values.lng} onChange={set('lng')} />
        </div>
        <Field label={t('floorNote')} value={values.floorNote} onChange={set('floorNote')} />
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
      {office && (
        <Section>
          <Button variant={office.active ? 'danger' : 'secondary'} onClick={() => archive.mutate(undefined)} busy={archive.isPending}>
            {office.active ? t('archive') : t('restore')}
          </Button>
          <ErrorText error={archive.error} />
        </Section>
      )}
    </form>
  )
}

/** One office: name, address, map point, floor note, contact, delivery fee. */
export function OfficeScreen({ id }: { id?: number }) {
  const api = useApi()
  const office = useQuery({
    queryKey: ['office', id],
    queryFn: ({ signal }) => api.get<Office>(`/api/cook/offices/${id}`, signal),
    enabled: id !== undefined,
  })

  return (
    <Screen title={id === undefined ? t('addOffice') : (office.data?.name ?? t('officesTitle'))}>
      {id !== undefined && office.isPending && <Loading />}
      <ErrorText error={office.error} />
      {(id === undefined || office.data) && <OfficeForm key={office.data?.id ?? 'new'} office={office.data} />}
    </Screen>
  )
}
