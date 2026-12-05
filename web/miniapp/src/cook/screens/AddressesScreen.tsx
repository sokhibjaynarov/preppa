import { useState } from 'react'
import { money } from '../../format.ts'
import { listClass, rowButtonClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { MapView } from '../../map/MapView.tsx'
import { Button, Empty, ErrorText, Loading, Screen } from '../../ui/ui.tsx'
import { useAddresses } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

/** Manzillar (SPEC "Oshpaz paneli" 7): shared addresses only. Archived ones are kept: orders point at them. */
export function AddressesScreen() {
  const api = useApi()
  const navigation = useNavigation()
  const [active, setActive] = useState(true)
  const addresses = useAddresses(active)

  return (
    <Screen title={t('addressesTitle')} actions={<Button onClick={() => navigation.push({ name: 'address' })}>{t('addAddress')}</Button>}>
      <Button variant="link" onClick={() => setActive(!active)}>
        {active ? t('showArchived') : t('showActive')}
      </Button>
      {addresses.isPending && <Loading />}
      <ErrorText error={addresses.error} onRetry={() => void addresses.refetch()} />
      {addresses.data && addresses.data.length === 0 && <Empty text={t('empty')} />}
      {addresses.data && (
        <MapView
          api={api}
          markers={addresses.data.flatMap((address) =>
            address.lat != null && address.lng != null ? [{ id: address.id, lat: address.lat, lng: address.lng, label: address.name }] : [],
          )}
        />
      )}
      <ul className={listClass}>
        {addresses.data?.map((address) => (
          <li key={address.id}>
            <button type="button" className={rowButtonClass} onClick={() => navigation.push({ name: 'address', id: address.id })}>
              <span>
                {address.name}
                {address.addressText && (
                  <>
                    <br />
                    <small className="text-[13px] text-tg-hint">{address.addressText}</small>
                  </>
                )}
              </span>
              <span>{t('sum', { sum: money(address.deliveryFee) })}</span>
            </button>
          </li>
        ))}
      </ul>
    </Screen>
  )
}
