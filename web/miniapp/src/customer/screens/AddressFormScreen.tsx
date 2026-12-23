import type { CustomerAddress } from '../../api/customerTypes.ts'
import { t } from '../../i18n/index.ts'
import { Loading, Screen } from '../../ui/ui.tsx'
import { AddressForm } from '../AddressForm.tsx'
import { useCustomerAddresses } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { LoadError } from '../ui.tsx'

/** A new personal address, or one to edit. `menuId`: opened from that menu's cart, whose order the new address is for. */
export function AddressFormScreen({ id, menuId }: { id?: number; menuId?: number }) {
  const { launch, carts } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const addresses = useCustomerAddresses(launch.groupRef, id !== undefined)
  const address = id === undefined ? undefined : addresses.data?.find((candidate) => candidate.id === id && candidate.kind === 'personal')
  // Not there: taken off on another device. The form stays with its typing, for a new address.
  const isNew = id === undefined || (addresses.data !== undefined && !address)

  const saved = (created: CustomerAddress) => {
    if (menuId !== undefined) carts.set(menuId, { ...carts.get(menuId), addressId: created.id })
    navigation.back()
  }

  return (
    <Screen title={t(isNew ? 'custNewAddressTitle' : 'custEditAddressTitle')}>
      {id !== undefined && addresses.isPending && <Loading />}
      {id !== undefined && <LoadError query={addresses} />}
      {(isNew || address) && <AddressForm id={id} address={address} onSaved={saved} />}
    </Screen>
  )
}
