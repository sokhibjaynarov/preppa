import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import type * as Api from '../api/contract.generated.ts'
import type { CustomerAddress, CustomerAddressInput, CustomerMe } from '../api/customerTypes.ts'
import { useSave } from '../api/useSave.ts'
import { t } from '../i18n/index.ts'
import { LocationFallback } from '../map/LocationFallback.tsx'
import { MapPicker } from '../map/MapPicker.tsx'
import type { MapPoint } from '../map/MapPicker.tsx'
import { useMainButton } from '../telegram/sdk.ts'
import { textProblem } from '../ui/checks.ts'
import { fieldRefusal } from '../ui/fieldRefusal.ts'
import { useFormCheck } from '../ui/formCheck.ts'
import { clearDraft, peekDraft, saveDraft, useDraftUntilLeft } from '../ui/formDraft.ts'
import { isGone } from '../ui/helpers.ts'
import { Alert, SaveBar, Field, FieldProblem, FieldRow, Section } from '../ui/ui.tsx'
import { customerKeys, useMe } from './queries.ts'
import { useCustomerSession } from './routes.ts'
import { CustomerError } from './ui.tsx'

const text = (value: string) => value.trim() || null

type Props = {
  /** The personal address to edit; none for a new one. */
  id?: number
  /** That address; none when it was taken off on another device: what is typed can still be saved, as a new address. */
  address?: CustomerAddress
  onSaved: (address: CustomerAddress) => void
}

/**
 * A personal address (SPEC "Manzillar va xarita"): the point is required (map, "Hozirgi joylashuvim" or the bot
 * fallback); name, text, entrance, floor, apartment, landmark and note are the customer's own words (no geocoder).
 */
export function AddressForm({ id, address, onSaved }: Props) {
  const { api } = useCustomerSession()
  const client = useQueryClient()
  const me = useMe()
  // Made once per form: a second "Saqlash" (slow network) gets the same address back, not a second one.
  const [requestId] = useState(() => globalThis.crypto.randomUUID())
  const [point, setPoint] = useState<MapPoint | null>(address?.lat != null && address.lng != null ? { lat: address.lat, lng: address.lng } : null)
  // Typing saved before the bot's chat opened (the map fallback) comes back, once.
  const [draft] = useState(() => peekDraft('customer', id ?? null))
  useDraftUntilLeft('customer', draft)
  const [values, setValues] = useState({
    name: address?.name ?? '',
    addressText: address?.addressText ?? '',
    entrance: address?.entrance ?? '',
    floor: address?.floor ?? '',
    apartment: address?.apartment ?? '',
    landmark: address?.landmark ?? '',
    note: address?.note ?? '',
    ...draft?.values,
  })
  const set = (field: keyof typeof values) => (event: { target: { value: string } }) => setValues({ ...values, [field]: event.target.value })

  // Into the lists and the profile at once, not after they are read again: this form opened once more, and the cart, must
  // not show what the address was before.
  const keep = (saved: CustomerAddress) => {
    client.setQueriesData<CustomerAddress[]>({ queryKey: customerKeys.allAddresses }, (list) =>
      list && (list.some((other) => other.id === saved.id) ? list.map((other) => (other.id === saved.id ? saved : other)) : [...list, saved]))
    client.setQueryData<CustomerMe>(customerKeys.me, (known) =>
      known?.profile?.address?.id === saved.id ? { ...known, profile: { ...known.profile, address: saved } } : known)
    return saved
  }

  const save = useSave(
    async (input: CustomerAddressInput) =>
      keep(
        address
          ? await api.put<CustomerAddress>(`/api/customer/addresses/${address.id}`, input)
          : await api.post<CustomerAddress>('/api/customer/addresses', { clientRequestId: requestId, ...input } satisfies Api.CustomerAddressRequest),
      ),
    [customerKeys.me, customerKeys.menus, customerKeys.allAddresses],
    (saved) => {
      clearDraft('customer')
      void client.invalidateQueries({ queryKey: customerKeys.me })
      onSaved(saved)
    },
    {
      done: 'saved',
      failed: async (error) => {
        if (isGone(error)) await client.invalidateQueries({ queryKey: customerKeys.allAddresses })
      },
    },
  )
  const gone = id !== undefined && !address

  const check = useFormCheck({ name: textProblem(values.name), point: point ? null : t('code_address_point_required') }, save.error)
  const refused = fieldRefusal(save.error, { name: t('fieldLength', { max: '100' }) })
  const submit = check.checked(() =>
    save.mutate({
      name: values.name.trim(),
      lat: point!.lat,
      lng: point!.lng,
      addressText: text(values.addressText),
      entrance: text(values.entrance),
      floor: text(values.floor),
      apartment: text(values.apartment),
      landmark: text(values.landmark),
      note: text(values.note),
    }),
  )
  const native = useMainButton({ text: t('custSaveAddress'), onClick: submit, loading: save.isPending })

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
        <p className="mb-2 text-sm text-tg-hint">{t('custAddressHint')}</p>
        <Field label={t('custAddressName')} value={values.name} onChange={set('name')} required maxLength={100} autoComplete="off" error={check.problem('name') ?? refused('name')} />
        <MapPicker
          api={api}
          value={point}
          onChange={setPoint}
          fallback={
            <LocationFallback
              api={api}
              path="/api/customer/location-request"
              botUsername={me.data?.cook.botUsername ?? null}
              canMessage={me.data?.profile?.canMessage ?? false}
              onWriteAccess={() => api.post('/api/customer/write-access')}
              beforeOpen={() => saveDraft('customer', address?.id ?? null, values)}
              onPoint={setPoint}
            />
          }
        />
        <FieldProblem text={check.problem('point')} />
      </Section>
      <Section>
        <Field label={t('addressText')} value={values.addressText} onChange={set('addressText')} maxLength={300} error={refused('addressText')} />
        <FieldRow columns={3}>
          <Field label={t('entrance')} value={values.entrance} onChange={set('entrance')} maxLength={100} error={refused('entrance')} />
          <Field label={t('floor')} value={values.floor} onChange={set('floor')} maxLength={100} error={refused('floor')} />
          <Field label={t('apartment')} value={values.apartment} onChange={set('apartment')} maxLength={100} error={refused('apartment')} />
        </FieldRow>
        <Field label={t('landmark')} value={values.landmark} onChange={set('landmark')} maxLength={100} error={refused('landmark')} />
        <Field label={t('addressNote')} value={values.note} onChange={set('note')} maxLength={100} error={refused('note')} />
      </Section>
      {gone && <Alert text={t('custAddressGone')} />}
      <CustomerError error={gone && isGone(save.error) ? null : save.error} />
      {!native && <SaveBar busy={save.isPending}>{t('custSaveAddress')}</SaveBar>}
    </form>
  )
}
