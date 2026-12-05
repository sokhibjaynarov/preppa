import { t } from '../../i18n/index.ts'
import { Loading, Screen } from '../../ui/ui.tsx'
import { AddressForm } from '../AddressForm.tsx'
import { useCustomerAddresses } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { CustomerError } from '../ui.tsx'

/** A new personal address, or one to edit (from "Profil" or the cart). */
export function AddressFormScreen({ id }: { id?: number }) {
  const { launch } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const addresses = useCustomerAddresses(launch.groupRef, id !== undefined)
  const address = id === undefined ? undefined : addresses.data?.find((candidate) => candidate.id === id && candidate.kind === 'personal')

  return (
    <Screen title={t(id === undefined ? 'custNewAddressTitle' : 'custEditAddressTitle')}>
      {id !== undefined && addresses.isPending && <Loading />}
      <CustomerError error={addresses.error} onRetry={() => void addresses.refetch()} />
      {(id === undefined || address) && <AddressForm address={address} onSaved={() => navigation.back()} />}
    </Screen>
  )
}
