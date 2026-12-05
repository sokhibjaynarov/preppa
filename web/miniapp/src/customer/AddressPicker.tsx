import { useQueryClient } from '@tanstack/react-query'
import { useEffect, useRef } from 'react'
import type { CustomerAddress, CustomerMe } from '../api/customerTypes.ts'
import { useSave } from '../api/useSave.ts'
import { money } from '../format.ts'
import { t } from '../i18n/index.ts'
import { addressTitle } from '../ui/address.ts'
import { Button, Loading, Section } from '../ui/ui.tsx'
import { customerKeys, useCustomerAddresses } from './queries.ts'
import { useCustomerSession } from './routes.ts'
import { CustomerError } from './ui.tsx'

type Props = {
  /** The selected address (highlighted). */
  current: CustomerAddress | null
  /** Onboarding: a group with one shared address picks it without asking (when the customer has none of their own). */
  autoSelectSingle?: boolean
  /** Picks for one order only (the cart); without it the pick becomes the profile's default. */
  onSelect?: (address: CustomerAddress) => void
  onChosen?: () => void
  /** "Yangi manzil qo'shish": the map and the form. */
  onAddNew: () => void
  /** Told when the list turns out empty (onboarding then opens the form at once). */
  onEmpty?: () => void
}

/**
 * The customer's addresses to order to: their own personal ones, their default, and the shared addresses linked to
 * the group they came from (signed group ref). The cook's other shared addresses are never listed.
 */
export function AddressPicker({ current, autoSelectSingle = false, onSelect, onChosen, onAddNew, onEmpty }: Props) {
  const { api, launch } = useCustomerSession()
  const client = useQueryClient()
  const addresses = useCustomerAddresses(launch.groupRef)
  const choose = useSave(
    (address: CustomerAddress) => api.patch<CustomerMe>('/api/customer/profile', { addressId: address.id, group: launch.groupRef }),
    [],
    (me) => {
      client.setQueryData(customerKeys.me, me)
      void client.invalidateQueries({ queryKey: customerKeys.menus })
      void client.invalidateQueries({ queryKey: ['customer', 'addresses'] })
      onChosen?.()
    },
  )
  const pick = (address: CustomerAddress) => {
    if (onSelect) {
      onSelect(address)
      onChosen?.()
    } else choose.mutate(address)
  }

  const list = addresses.data
  const single = autoSelectSingle && list?.length === 1 && list[0]!.kind === 'shared' ? list[0]! : null
  const autoChosen = useRef(false)
  useEffect(() => {
    if (!single || autoChosen.current) return
    autoChosen.current = true
    if (current?.id === single.id) onChosen?.()
    else choose.mutate(single)
  }, [single, current, choose, onChosen])

  const empty = list?.length === 0
  useEffect(() => {
    if (empty) onEmpty?.()
  }, [empty, onEmpty])

  if (addresses.isPending) return <Loading />
  if (addresses.error) return <CustomerError error={addresses.error} onRetry={() => void addresses.refetch()} />
  if (single) return choose.error ? <CustomerError error={choose.error} onRetry={() => choose.mutate(single)} /> : <Loading />

  return (
    <Section title={t('custChooseAddress')}>
      <ul className="divide-y divide-tg-line">
        {list!.map((address) => (
          <li key={address.id}>
            <button
              type="button"
              className="flex min-h-11 w-full items-center justify-between gap-3 py-3 text-left aria-pressed:font-bold aria-pressed:text-tg-link"
              aria-pressed={current?.id === address.id}
              disabled={choose.isPending}
              onClick={() => pick(address)}
            >
              <span className="min-w-0 flex-1 break-words">
                {addressTitle(address.name, address.floor)}
                {address.addressText && <small className="text-[13px] text-tg-hint"> · {address.addressText}</small>}
              </span>
              <small className="text-[13px] text-tg-hint">{t('custDeliveryFee', { sum: money(address.deliveryFee) })}</small>
            </button>
          </li>
        ))}
      </ul>
      <CustomerError error={choose.error} />
      <Button variant="link" onClick={onAddNew}>
        {t('custNewAddress')}
      </Button>
    </Section>
  )
}
